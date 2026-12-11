#!/usr/bin/env python3
"""スカパー！の映画放送予定を指定月のJSONとして取得する。"""

from __future__ import annotations

import argparse
import calendar
import json
import math
import os
import re
import sys
import tempfile
import time
import unicodedata
from datetime import date, datetime, timedelta, timezone
from html.parser import HTMLParser
from pathlib import Path
from urllib.error import HTTPError, URLError
from urllib.parse import urlencode, urljoin, urlsplit
from urllib.request import Request, urlopen

BASE_URL = "https://www.skyperfectv.co.jp"
SEARCH_URL = BASE_URL + "/program/search/"
CHANNELS_URL = BASE_URL + "/api/v1/channels/121"
JST = timezone(timedelta(hours=9))
MAX_PAGES = 2000
DEFAULT_DETAIL_CACHE = Path(__file__).resolve().parent / ".cache" / "program-details.json"


class ScheduleError(Exception):
    """取得結果を安全に利用できない場合のエラー。"""


class SearchPage(HTMLParser):
    """公開検索ページの番組カードとページ情報を読み取る。"""

    def __init__(self, html: str):
        super().__init__(convert_charrefs=True)
        self.records: list[dict] = []
        self.fields: dict[str, str] = {}
        self.page_index: int | None = None
        self.page_count: int | None = None
        self._depth = 0
        self._item_depth = 0
        self._record: dict | None = None
        self._capture: tuple[str, str] | None = None
        self.feed(html)
        self.close()
        if self.page_index is None or self.page_count is None or self._record:
            raise ScheduleError("検索ページの構造が変わったか、エラーページが返されました。")
        if not 0 <= self.page_count <= MAX_PAGES:
            raise ScheduleError("検索ページ数が不正です。")
        if bool(self.records) != bool(self.page_count):
            raise ScheduleError("検索件数と番組カードが一致しません。")

    def handle_starttag(self, tag: str, attrs: list[tuple[str, str | None]]):
        attr = dict(attrs)
        classes = (attr.get("class") or "").split()
        if tag == "input":
            value = attr.get("value") or ""
            if attr.get("id") in ("damCurrentPage", "damCPages"):
                if not value.isdecimal():
                    raise ScheduleError("検索ページ情報が不正です。")
                if attr["id"] == "damCurrentPage":
                    self.page_index = int(value)
                else:
                    self.page_count = int(value)
            if "j-query-field" in classes:
                self.fields[attr.get("data-query_key") or ""] = value
        if tag == "div":
            self._depth += 1
            if "p-program__item" in classes:
                if self._record is not None:
                    raise ScheduleError("番組カードの構造が不正です。")
                self._item_depth = self._depth
                self._record = {"rawTitle": "", "time": "", "isFree": None}
        if self._record is None:
            return
        if tag == "h4" and "p-program__ttl" in classes:
            self._capture = (tag, "rawTitle")
        elif tag == "p" and "p-program__date" in classes:
            self._capture = (tag, "time")
        elif tag == "a" and "p-program__link" in classes:
            self._record["url"] = attr.get("href")
        elif tag == "img" and "js-img-program-channel" in classes:
            self._record["number"] = attr.get("data-channelnum")
            self._record["siType"] = attr.get("data-sitype")
        elif tag == "img" and attr.get("alt") == "無料":
            self._record["isFree"] = True
        elif tag == "button" and "data-infoid" in attr:
            self._record["sourceBroadcastId"] = attr["data-infoid"]

    def handle_endtag(self, tag: str):
        if self._capture and tag == self._capture[0]:
            self._capture = None
        if tag == "div":
            if self._record is not None and self._depth == self._item_depth:
                self.records.append(self._record)
                self._record = None
                self._capture = None
            self._depth -= 1

    def handle_data(self, data: str):
        if self._record is not None and self._capture:
            self._record[self._capture[1]] += data


class HttpClient:
    def __init__(self, timeout: float = 30, interval: float = 1):
        self.timeout = timeout
        self.interval = interval
        self._last_request = 0.0

    def get(self, url: str) -> str:
        for attempt in range(3):
            time.sleep(max(0, self.interval - (time.monotonic() - self._last_request)))
            self._last_request = time.monotonic()
            request = Request(url, headers={"User-Agent": "MovieRegistry-BroadcastSchedule/1.0"})
            try:
                with urlopen(request, timeout=self.timeout) as response:
                    return response.read().decode("utf-8-sig")
            except HTTPError as error:
                if error.code not in (429, 500, 502, 503, 504) or attempt == 2:
                    raise ScheduleError(f"HTTP {error.code}: {url}") from error
                retry_after = error.headers.get("Retry-After", "")
                delay = min(float(retry_after), 30) if retry_after.isdecimal() else 2 ** attempt
            except (URLError, TimeoutError, OSError) as error:
                if attempt == 2:
                    raise ScheduleError(f"通信に失敗しました: {url}: {error}") from error
                delay = 2 ** attempt
            except UnicodeError as error:
                raise ScheduleError(f"UTF-8で読み取れません: {url}") from error
            time.sleep(delay)
        raise ScheduleError("通信の再試行回数を超えました。")


class ProgramDetail(HTMLParser):
    """対象番組のジャンル・説明・製作年を読み取る。"""

    def __init__(self, html: str):
        super().__init__(convert_charrefs=True)
        self.production_info: list[str] = []
        self.genres: list[str] = []
        self.description = ""
        self._description_depth = 0
        self._headline = ""
        self._in_headline = False
        self._depth = 0
        self._data_depth = 0
        self._capture: str | None = None
        self._label = ""
        self._value = ""
        self.feed(html)
        self.close()
        if not self._headline.strip():
            raise ScheduleError("番組詳細を読み取れません。ページ構造の変更または取得エラーの可能性があります。")

    def handle_starttag(self, tag: str, attrs: list[tuple[str, str | None]]):
        classes = (dict(attrs).get("class") or "").split()
        if tag == "h1" and "p-headline__ttl" in classes:
            self._in_headline = True
        if tag == "div":
            self._depth += 1
            if "p-info__data" in classes:
                self._data_depth = self._depth
            if not self._description_depth and ("p-info__detail" in classes or "p-info__cast" in classes):
                self._description_depth = self._depth
        if self._data_depth and tag in ("dt", "dd"):
            self._capture = tag
            if tag == "dt":
                self._label = ""
            else:
                self._value = ""
        if self._capture and tag == "br":
            self.handle_data("\n")

    def handle_endtag(self, tag: str):
        if tag == "h1":
            self._in_headline = False
        if tag == self._capture:
            if tag == "dd":
                label = unicodedata.normalize("NFKC", self._label).strip().rstrip(":").strip()
                if label in ("制作", "製作", "制作年", "製作年"):
                    self.production_info.append(self._value)
                elif label == "ジャンル":
                    self.genres.append(" ".join(self._value.split()))
            self._capture = None
        if tag == "div":
            if self._depth == self._description_depth:
                self._description_depth = 0
                self.description += "\n"
            if self._depth == self._data_depth:
                self._data_depth = 0
                self._capture = None
                self._label = ""
            self._depth -= 1

    def handle_data(self, data: str):
        if self._description_depth:
            self.description += data
        if self._in_headline:
            self._headline += data
        if self._capture == "dt":
            self._label += data
        elif self._capture == "dd":
            self._value += data

    def production_year(self) -> int | None:
        years = {year for value in self.production_info
                 if (year := parse_production_year(value)) is not None}
        return years.pop() if len(years) == 1 else None

    def movie_classification(self) -> str:
        roots = [re.split(r"[/／]", value)[0].strip() for value in self.genres]
        if not roots or all(not root for root in roots):
            return "unconfirmed"
        if "映画" not in roots or any(root in ("ドラマ", "劇場", "情報") for root in roots):
            return "nonMovieGenre"
        if all(re.search(r"[/／]\s*その他\s*$", value) for value in self.genres):
            return "unconfirmed"
        title = unicodedata.normalize("NFKC", self._headline)
        description = unicodedata.normalize("NFKC", self.description)
        movie_title = bool(re.search(r"\[映\]|劇場版|THE\s+MOVIE|(?:^|[\s\]])(?:韓国|中国|日本)?映画\s*[「『]", title, re.I))
        if re.search(r"^(?:\[[^]]*\]\s*)*(?:情報番組|インフォメーション|番組案内|テレビショッピング)(?:$|\s)", title):
            return "relatedProgram"
        if re.search(r"(?:紀行|旅|映画情報|映画紹介|バラエティ|ショッピング|通販)番組(?:です|[。！!])", description):
            return "relatedProgram"
        if re.search(r"#\s*[0-9]+|第\s*[0-9]+\s*話|シーズン\s*[0-9]+", title) and not movie_title:
            return "episodicProgram"
        adaptation = movie_title or bool(re.search(r"劇場版|長編映画|映画化|映画版", description))
        if re.search(r"全\s*[0-9]+\s*話|(?:TV|テレビ|WEB)アニメ|連続ドラマ|ドラマシリーズ|アニメシリーズ", description, re.I) and not adaptation:
            return "episodicProgram"
        return "movie"


def parse_production_year(info: str) -> int | None:
    text = unicodedata.normalize("NFKC", info)
    year_pattern = r"(?:18|19|20)[0-9]{2}"
    range_pattern = r"(?:年)?\s*[-~〜～/・、,ー−]\s*" + year_pattern
    matches = list(re.finditer(r"(?:製作|制作)(?:年)?\s*:?\s*(" + year_pattern + r")(?![0-9])", text))
    if any(re.match(range_pattern, text[match.end():]) for match in matches):
        return None
    explicit = [match.group(1) for match in matches]
    explicit += re.findall(r"(?<![0-9])(" + year_pattern + r")\s*年\s*(?:製作|制作)", text)
    if explicit:
        return int(explicit[0]) if len(set(explicit)) == 1 else None
    leading = re.match(r"\s*(" + year_pattern + r")(?:年)?(?=$|[\s・/(:])", text)
    if not leading:
        return None
    if re.match(range_pattern, text[leading.end():]):
        return None
    return int(leading.group(1))


def load_detail_cache(path: Path | None) -> dict[str, dict]:
    if path is None or not path.exists():
        return {}
    try:
        data = json.loads(path.read_text(encoding="utf-8"))
    except (ValueError, UnicodeError) as error:
        raise ScheduleError(f"番組詳細キャッシュが不正です: {path}") from error
    if isinstance(data, dict) and data.get("schemaVersion") == 1:
        years = data.get("years")
        if isinstance(years, dict) and all(type(year) is int and 1800 <= year <= 2099 for year in years.values()):
            return {}
    programs = data.get("programs") if isinstance(data, dict) and data.get("schemaVersion") == 2 else None
    if not isinstance(programs, dict):
        raise ScheduleError(f"番組詳細キャッシュの形式が不正です: {path}")
    for program in programs.values():
        if not isinstance(program, dict):
            raise ScheduleError(f"番組詳細キャッシュの内容が不正です: {path}")
        year, genres = program.get("productionYear"), program.get("genres")
        if ((year is not None and (type(year) is not int or not 1800 <= year <= 2099))
                or program.get("classification") not in ("movie", "nonMovieGenre", "episodicProgram", "relatedProgram")
                or not isinstance(genres, list) or not all(isinstance(genre, str) for genre in genres)):
            raise ScheduleError(f"番組詳細キャッシュの内容が不正です: {path}")
    return programs


def filter_movies(client: HttpClient, result: dict, cache_path: Path | None = None, include_year: bool = True):
    by_url: dict[str, list[dict]] = {}
    for item in result["items"]:
        by_url.setdefault(item["programUrl"], []).append(item)
    cache = load_detail_cache(cache_path)
    decisions: dict[str, dict] = {}
    dirty = False
    try:
        for index, (url, items) in enumerate(by_url.items(), 1):
            program = cache.get(url)
            if program is None or (include_year and program["classification"] == "movie" and program["productionYear"] is None):
                try:
                    detail = ProgramDetail(client.get(url))
                    program = {"productionYear": detail.production_year(), "genres": detail.genres,
                               "classification": detail.movie_classification()}
                except ScheduleError as error:
                    if not isinstance(error.__cause__, HTTPError) or error.__cause__.code not in (404, 410):
                        raise
                    program = {"productionYear": None, "genres": [], "classification": "unavailable"}
                if program["classification"] not in ("unconfirmed", "unavailable"):
                    cache[url] = program
                    dirty = True
            decisions[url] = program
            for item in items:
                item["productionYear"] = program["productionYear"] if include_year else None
                item["sourceGenres"] = program["genres"]
            if index == 1 or index % 10 == 0 or index == len(by_url):
                print(f"映画判定: {index}/{len(by_url)}番組", file=sys.stderr)
    finally:
        if cache_path is not None and dirty:
            cache_path.parent.mkdir(parents=True, exist_ok=True)
            write_json({"schemaVersion": 2, "programs": cache}, str(cache_path))
    counts: dict[str, int] = {}
    movies = []
    for item in result["items"]:
        classification = decisions[item["programUrl"]]["classification"]
        if classification == "movie":
            movies.append(item)
        else:
            counts[classification] = counts.get(classification, 0) + 1
    result["filtering"] = {"candidateCount": len(result["items"]), "movieBroadcastCount": len(movies),
                           "excludedCount": len(result["items"]) - len(movies), "excludedByReason": counts}
    result["items"] = movies
    unconfirmed = counts.get("unconfirmed", 0) + counts.get("unavailable", 0)
    if unconfirmed:
        result["coverage"]["warnings"].append(f"映画と確認できない候補を{unconfirmed}件除外しました。")
    print(f"映画のみ: {len(movies)}件、除外: {sum(counts.values())}件", file=sys.stderr)
    missing = sum(item["productionYear"] is None for item in movies) if include_year else 0
    if missing:
        result["coverage"]["warnings"].append(f"製作年を確認できない放送予定が{missing}件あります。productionYearはnullです。")


def parse_month(value: str) -> date:
    if not re.fullmatch(r"[0-9]{4}-[0-9]{2}", value):
        raise argparse.ArgumentTypeError("年月はYYYY-MM形式で指定してください。")
    try:
        result = date.fromisoformat(value + "-01")
        if result.year == 9999:
            raise ValueError
        return result
    except ValueError as error:
        raise argparse.ArgumentTypeError("有効な年月を指定してください。") from error


def positive_number(value: str) -> float:
    result = float(value)
    if not math.isfinite(result) or result <= 0:
        raise argparse.ArgumentTypeError("有限の正数を指定してください。")
    return result


def month_after(day: date) -> date:
    year, month = (day.year + 1, 1) if day.month == 12 else (day.year, day.month + 1)
    return date(year, month, min(day.day, calendar.monthrange(year, month)[1]))


def load_channels(client: HttpClient) -> dict[str, dict]:
    try:
        data = json.loads(client.get(CHANNELS_URL))
    except ValueError as error:
        raise ScheduleError("チャンネルマスターがJSONではありません。") from error
    if not isinstance(data, list) or not data:
        raise ScheduleError("チャンネルマスターの構造が不正です。")
    channels = {}
    for row in data:
        if not isinstance(row, dict):
            raise ScheduleError("チャンネル情報の構造が不正です。")
        band = {"1": "BS", "2": "CS"}.get(row.get("channel_type"))
        number, name = row.get("channel_number"), row.get("title")
        if not band or not isinstance(number, str) or not re.fullmatch(r"[0-9]{3}", number):
            raise ScheduleError("BS・CSチャンネル番号を読み取れません。")
        if not isinstance(name, str) or not name.strip():
            raise ScheduleError("チャンネル名を読み取れません。")
        key = band + number
        if key not in channels or row.get("image_quality") == "2":
            channels[key] = {"band": band, "channelNumber": number,
                             "channelName": unicodedata.normalize("NFKC", name).strip()}
    return channels


def normalize_title(raw_title: str) -> str:
    title = unicodedata.normalize("NFKC", raw_title)
    title = re.sub(r"\[(?:映|字|吹|二|初|再|終|無|無料|字幕|字幕版|吹替|吹替版|SS|S|HV|HD|2K|4K|5\.1|R15\+|R18\+)\]", "", title)
    title = re.sub(r"(?:\((?:日本語)?(?:字幕|吹替)版\)|【(?:日本語)?(?:字幕|吹替)版】)", "", title)
    return " ".join(title.split())


def parse_times(value: str, month: date) -> tuple[datetime, datetime]:
    match = re.fullmatch(r"\s*([0-9]{1,2})/([0-9]{1,2})\([^)]*\)([0-9]{1,2}):([0-9]{2})[～〜~]([0-9]{1,2}):([0-9]{2})\s*", value)
    if not match:
        raise ScheduleError(f"放送日時を読み取れません: {value!r}")
    mon, day, hour, minute, end_hour, end_minute = map(int, match.groups())
    year = month.year + (1 if month.month == 12 and mon == 1 else -1 if month.month == 1 and mon == 12 else 0)
    if hour > 47 or end_hour > 47 or minute > 59 or end_minute > 59:
        raise ScheduleError(f"放送時刻が不正です: {value!r}")
    try:
        midnight = datetime(year, mon, day, tzinfo=JST)
        start = midnight + timedelta(hours=hour, minutes=minute)
        end = midnight + timedelta(hours=end_hour, minutes=end_minute)
    except ValueError as error:
        raise ScheduleError(f"放送日が不正です: {value!r}") from error
    if end < start:
        end += timedelta(days=1)
    if end <= start or end - start > timedelta(days=1):
        raise ScheduleError(f"放送の長さが不正です: {value!r}")
    return start, end


def convert_record(record: dict, month: date, channels: dict[str, dict]) -> dict:
    band = {"1": "BS", "2": "CS"}.get(record.get("siType"))
    key = (band or "") + (record.get("number") or "")
    if key not in channels:
        raise ScheduleError(f"検索対象外または不明なチャンネルです: {key}")
    raw_title = " ".join(record["rawTitle"].split())
    title = normalize_title(raw_title)
    if not title:
        raise ScheduleError("映画名が空です。")
    start, end = parse_times(record["time"], month)
    link = record.get("url")
    if not isinstance(link, str) or not link:
        raise ScheduleError("番組ページURLがありません。")
    program_url = urljoin(BASE_URL, link)
    if urlsplit(program_url).scheme != "https" or urlsplit(program_url).netloc != urlsplit(BASE_URL).netloc:
        raise ScheduleError(f"番組ページURLが不正です: {link}")
    audio = "Unknown"
    if re.search(r"吹替|\[吹\]", raw_title):
        audio = "Dubbed"
    elif re.search(r"字幕", raw_title):
        audio = "Subtitled"
    return {"title": title, "rawTitle": raw_title, "productionYear": None, **channels[key],
            "startsAt": start.isoformat(), "endsAt": end.isoformat(),
            "audio": audio, "isFree": record["isFree"], "quality": None,
            "programUrl": program_url, "sourceBroadcastId": record.get("sourceBroadcastId")}


def collect(client: HttpClient, month: date, requested_channels: list[str], now: datetime) -> dict:
    now = now.astimezone(JST)
    today = now.date()
    month_end = month_after(month) - timedelta(days=1)
    searchable_to = month_after(today)
    query_from, query_to = max(month, today), min(month_end, searchable_to)
    if query_from > query_to:
        raise ScheduleError("指定月は掲載範囲外です。取得可能なのは当日から約1か月先までです。")
    warnings = []
    is_partial = month <= today or month_end > searchable_to
    if is_partial:
        warnings.append("指定月の全期間は取得できません。取得元に掲載されている期間の放送予定のみを出力します。")
    channels = load_channels(client)
    if requested_channels:
        unknown = sorted(set(requested_channels) - channels.keys())
        if unknown:
            raise ScheduleError("対象外のチャンネルです: " + ", ".join(unknown))
        channels = {key: channels[key] for key in sorted(set(requested_channels))}
    params = {"mode": "date_order", "genre": "R000", "channel": ",".join(sorted(channels)),
              "from": query_from.strftime("%Y%m%d"), "to": query_to.strftime("%Y%m%d")}
    items: dict[tuple, dict] = {}
    page_number, page_count = 1, 1
    previous_pages: set[tuple] = set()
    while page_number <= page_count:
        page = SearchPage(client.get(SEARCH_URL + "?" + urlencode({**params, "page": page_number})))
        if page.page_index != page_number - 1 or any(page.fields.get(k) != v for k, v in params.items()):
            raise ScheduleError("検索条件またはページ番号が反映されていません。")
        if page_number == 1:
            page_count = page.page_count
        elif page_count != page.page_count:
            raise ScheduleError("取得中に検索ページ数が変わりました。再実行してください。")
        signature = tuple((r.get("siType"), r.get("number"), r["rawTitle"], r["time"]) for r in page.records)
        if signature in previous_pages:
            raise ScheduleError("同じ検索ページが繰り返し返されました。")
        previous_pages.add(signature)
        for record in page.records:
            item = convert_record(record, month, channels)
            start = datetime.fromisoformat(item["startsAt"])
            if (start.year, start.month) != (month.year, month.month):
                continue
            key = (item["band"], item["channelNumber"], item["startsAt"])
            if key in items and any(items[key][field] != item[field] for field in ("title", "endsAt")):
                raise ScheduleError("同一チャンネル・開始日時の放送内容が一致しません。")
            items.setdefault(key, item)
        print(f"取得: {page_number}/{page_count}ページ、{len(items)}件", file=sys.stderr)
        page_number += 1
    return {"schemaVersion": 1, "month": month.strftime("%Y-%m"), "timeZone": "Asia/Tokyo",
            "retrievedAt": now.isoformat(), "source": {"name": "スカパー！", "url": SEARCH_URL},
            "coverage": {"queriedFrom": query_from.isoformat(), "queriedTo": query_to.isoformat(),
                         "isPartial": is_partial, "channels": sorted(channels), "warnings": warnings},
            "items": sorted(items.values(), key=lambda r: (r["startsAt"], r["band"], r["channelNumber"], r["title"]))}


def write_json(result: dict, output: str):
    content = json.dumps(result, ensure_ascii=False, indent=2) + "\n"
    if output == "-":
        sys.stdout.write(content)
        return
    target = Path(output)
    temporary = None
    try:
        with tempfile.NamedTemporaryFile(mode="w", encoding="utf-8", newline="\n",
                                         dir=target.resolve().parent, delete=False) as file:
            temporary = Path(file.name)
            file.write(content)
        os.replace(temporary, target)
    finally:
        if temporary and temporary.exists():
            temporary.unlink()


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--month", required=True, type=parse_month, help="取得対象の年月 (YYYY-MM)")
    parser.add_argument("--output", "-o", default="-", help="出力先JSON。省略時は標準出力")
    parser.add_argument("--channel", action="append", default=[], help="BS193、CS240など。複数指定可能")
    parser.add_argument("--timeout", type=positive_number, default=30, help="通信タイムアウト秒 (既定: 30)")
    parser.add_argument("--interval", type=positive_number, default=1, help="リクエスト間隔秒 (既定: 1)")
    parser.add_argument("--detail-cache", "--year-cache", dest="detail_cache", default=str(DEFAULT_DETAIL_CACHE), help="映画判定・製作年キャッシュのパス。-で無効")
    parser.add_argument("--skip-production-year", action="store_true", help="製作年の出力を省略する（映画判定は行う）")
    args = parser.parse_args(argv)
    for stream in (sys.stdout, sys.stderr):
        if hasattr(stream, "reconfigure"):
            stream.reconfigure(encoding="utf-8")
    try:
        client = HttpClient(args.timeout, args.interval)
        result = collect(client, args.month,
                         [value.upper() for value in args.channel], datetime.now(JST))
        cache_path = None if args.detail_cache == "-" else Path(args.detail_cache)
        filter_movies(client, result, cache_path, include_year=not args.skip_production_year)
        write_json(result, args.output)
        for warning in result["coverage"]["warnings"]:
            print("注意: " + warning, file=sys.stderr)
        print(f"完了: {len(result['items'])}件", file=sys.stderr)
        return 0
    except (ScheduleError, OSError) as error:
        print(f"エラー: {error}", file=sys.stderr)
        return 1
    except KeyboardInterrupt:
        print("中断しました。", file=sys.stderr)
        return 130


if __name__ == "__main__":
    sys.exit(main())
