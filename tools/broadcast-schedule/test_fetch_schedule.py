"""ネットワークを使わずに番組表の解釈とCLIの出力を検証する。"""

import contextlib
import io
import json
import tempfile
import unittest
from datetime import date, datetime
from pathlib import Path
from unittest.mock import patch
from urllib.error import HTTPError, URLError
from urllib.parse import parse_qs, urlsplit

import fetch_schedule as cli


CHANNELS = [
    {"channel_type": "1", "channel_number": "193", "title": "ＷＯＷＯＷシネマ", "image_quality": "2"},
    {"channel_type": "2", "channel_number": "240", "title": "ムービープラス", "image_quality": "2"},
]


def card(title="[映]映画A【日本語吹替版】", clock="11/30(月)23:00～01:00",
         number="193", si_type="1", free=False):
    return f'''<div class="p-program__item" data-relationid="1">
      <div><button data-infoid="123"></button></div>
      <a class="p-program__link" href="/program/detail/?uid=c456">
        <div><h4 class="p-program__ttl">{title}</h4></div>
        <div><img class="js-img-program-channel" data-channelnum="{number}" data-sitype="{si_type}">
        <p class="p-program__date">{clock}</p>
        {'<p><img alt="無料"></p>' if free else ''}</div>
      </a></div>'''


def page(cards, params, index=0, count=1):
    fields = "".join(f'<input class="j-query-field" data-query_key="{k}" value="{v}">' for k, v in params.items())
    return f'''<html><div>{cards}</div>{fields}
      <input id="damCurrentPage" value="{index}">
      <input id="damCPages" value="{count}"></html>'''


def detail(production="2024　日本", label="制作：", genre="映画", title="映画A", description="物語は1999年。放送は2026年。"):
    return f'''<html><h1 class="p-headline__ttl">{title}</h1>
      <div class="p-info__data"><dl><dt>ジャンル：</dt><dd>{genre}</dd></dl>
      <dl><dt>{label}</dt><dd>{production}</dd></dl></div>
      <div class="p-info__detail"><p>{description}</p></div>
      <div class="c-copyright">(C) 2001</div></html>'''


class DetailClient:
    def __init__(self, pages):
        self.pages = pages
        self.urls = []

    def get(self, url):
        self.urls.append(url)
        response = self.pages[url]
        if isinstance(response, Exception):
            raise response
        return response


def year_result(*urls):
    return {"coverage": {"warnings": []},
            "items": [{"title": "同名映画", "productionYear": None, "programUrl": url} for url in urls]}


class FakeClient:
    def __init__(self, pages, count=None):
        self.pages = pages
        self.count = len(pages) if count is None else count
        self.urls = []

    def get(self, url):
        self.urls.append(url)
        if url == cli.CHANNELS_URL:
            return json.dumps(CHANNELS)
        params = {k: v[0] for k, v in parse_qs(urlsplit(url).query).items()}
        index = int(params.pop("page")) - 1
        return page(self.pages[index], params, index=index, count=self.count)


class ScheduleTests(unittest.TestCase):
    def setUp(self):
        self.stderr = contextlib.redirect_stderr(io.StringIO())
        self.stderr.__enter__()
        self.addCleanup(self.stderr.__exit__, None, None, None)

    def test_month_validation_and_leap_year(self):
        self.assertEqual(cli.parse_month("2028-02"), date(2028, 2, 1))
        self.assertEqual(cli.month_after(date(2028, 1, 31)), date(2028, 2, 29))
        for value in ("11", "2026-1", "2026-13", "0000-01", "9999-12"):
            with self.subTest(value=value), self.assertRaises(cli.argparse.ArgumentTypeError):
                cli.parse_month(value)

    def test_times_roll_over_midnight_and_new_year(self):
        start, end = cli.parse_times("12/31(木)23:30～01:45", date(2026, 12, 1))
        self.assertEqual(start.isoformat(), "2026-12-31T23:30:00+09:00")
        self.assertEqual(end.isoformat(), "2027-01-01T01:45:00+09:00")
        start, end = cli.parse_times("12/31(木)25:00～27:00", date(2027, 1, 1))
        self.assertEqual(start.isoformat(), "2027-01-01T01:00:00+09:00")
        self.assertEqual(end.hour, 3)

    def test_invalid_dates_times_and_zero_duration_fail(self):
        for clock in ("11/31(月)23:00～01:00", "11/01(日)12:60～14:00",
                      "11/01(日)48:00～49:00", "11/01(日)01:00～01:00", "日時未定"):
            with self.subTest(clock=clock), self.assertRaises(cli.ScheduleError):
                cli.parse_times(clock, date(2026, 11, 1))

    def test_title_retains_work_name_and_year(self):
        self.assertEqual(cli.normalize_title("[映][SS]映画Ａ（2024年）【日本語吹替版】"), "映画A(2024年)")
        self.assertEqual(cli.normalize_title("[REC]／レック"), "[REC]/レック")

    def test_card_parses_nested_markup_entities_and_unknown_audio(self):
        parsed = cli.SearchPage(page(card(title="[映][字]映画A &amp; B"), {}))
        channels = cli.load_channels(FakeClient([]))
        item = cli.convert_record(parsed.records[0], date(2026, 11, 1), channels)
        self.assertEqual(item["rawTitle"], "[映][字]映画A & B")
        self.assertEqual(item["title"], "映画A & B")
        self.assertEqual(item["channelName"], "WOWOWシネマ")
        self.assertEqual(item["audio"], "Unknown")
        self.assertIsNone(item["isFree"])
        self.assertEqual(item["sourceBroadcastId"], "123")
        self.assertTrue(item["programUrl"].startswith(cli.BASE_URL))

    def test_explicit_dubbed_subtitled_and_free(self):
        channels = cli.load_channels(FakeClient([]))
        for title, audio in (("映画A【日本語吹替版】", "Dubbed"), ("映画A（字幕版）", "Subtitled")):
            parsed = cli.SearchPage(page(card(title=title, free=True), {}))
            item = cli.convert_record(parsed.records[0], date(2026, 11, 1), channels)
            self.assertEqual(item["audio"], audio)
            self.assertTrue(item["isFree"])

    def test_all_pages_deduplicate_sort_and_filter_by_actual_start_month(self):
        client = FakeClient([
            card(clock="10/31(土)23:00～01:00") + card() + card(),
            card(title="映画B", clock="11/01(日)25:00～27:00", number="240", si_type="2"),
        ])
        result = cli.collect(client, date(2026, 11, 1), [], datetime(2026, 10, 31, tzinfo=cli.JST))
        self.assertEqual([i["title"] for i in result["items"]], ["映画B", "映画A"])
        self.assertEqual(result["items"][0]["startsAt"], "2026-11-02T01:00:00+09:00")
        self.assertEqual(result["items"][1]["endsAt"], "2026-12-01T01:00:00+09:00")
        self.assertFalse(result["coverage"]["isPartial"])
        self.assertEqual(len(client.urls), 3)
        self.assertNotIn("movieId", result["items"][0])
        self.assertNotIn("tmdbId", result["items"][0])

    def test_partial_month_and_channel_selection(self):
        client = FakeClient([card()])
        result = cli.collect(client, date(2026, 11, 1), ["BS193"], datetime(2026, 11, 2, tzinfo=cli.JST))
        self.assertTrue(result["coverage"]["isPartial"])
        self.assertEqual(result["coverage"]["queriedFrom"], "2026-11-02")
        self.assertEqual(result["coverage"]["channels"], ["BS193"])
        self.assertTrue(result["coverage"]["warnings"])

    def test_unpublished_and_past_months_do_not_request(self):
        for month in (date(2026, 10, 1), date(2027, 1, 1)):
            client = FakeClient([])
            with self.assertRaises(cli.ScheduleError):
                cli.collect(client, month, [], datetime(2026, 11, 2, tzinfo=cli.JST))
            self.assertEqual(client.urls, [])

    def test_unknown_channels_fail(self):
        with self.assertRaises(cli.ScheduleError):
            cli.collect(FakeClient([]), date(2026, 11, 1), ["BS999"], datetime(2026, 11, 2, tzinfo=cli.JST))

    def test_premium_channel_is_not_misclassified_as_bs_or_cs(self):
        channels = cli.load_channels(FakeClient([]))
        parsed = cli.SearchPage(page(card(number="633", si_type="3"), {}))
        with self.assertRaises(cli.ScheduleError):
            cli.convert_record(parsed.records[0], date(2026, 11, 1), channels)

    def test_error_pages_and_incomplete_cards_fail(self):
        for html in ("<html>一時的なエラー</html>", page("", {}, count=1)):
            with self.assertRaises(cli.ScheduleError):
                cli.SearchPage(html)
        parsed = cli.SearchPage(page(card().replace('class="p-program__date"', 'class="changed"'), {}))
        with self.assertRaises(cli.ScheduleError):
            cli.convert_record(parsed.records[0], date(2026, 11, 1), cli.load_channels(FakeClient([])))

    def test_repeated_page_or_ignored_query_fails(self):
        client = FakeClient([card(), card()])
        with self.assertRaises(cli.ScheduleError):
            cli.collect(client, date(2026, 11, 1), [], datetime(2026, 11, 2, tzinfo=cli.JST))
        with patch.object(cli.SearchPage, "__init__", autospec=True) as init:
            def ignore_query(instance, html):
                instance.records = []
                instance.fields = {}
                instance.page_count = 0
                instance.page_index = 0
            init.side_effect = ignore_query
            with self.assertRaises(cli.ScheduleError):
                cli.collect(FakeClient([""]), date(2026, 11, 1), [], datetime(2026, 11, 2, tzinfo=cli.JST))

    def test_legitimate_empty_result(self):
        result = cli.collect(FakeClient([""], count=0), date(2026, 11, 1), [], datetime(2026, 11, 2, tzinfo=cli.JST))
        self.assertEqual(result["items"], [])

    def test_json_is_utf8_and_replaces_output_only_after_collection(self):
        with tempfile.TemporaryDirectory() as directory:
            target = Path(directory) / "放送予定.json"
            cli.write_json({"items": [{"title": "映画"}]}, str(target))
            original = target.read_bytes()
            self.assertIn("映画", original.decode("utf-8"))
            with patch.object(cli, "collect", side_effect=cli.ScheduleError("通信失敗")):
                self.assertEqual(cli.main(["--month", "2026-11", "-o", str(target)]), 1)
            self.assertEqual(target.read_bytes(), original)
            self.assertEqual(list(Path(directory).iterdir()), [target])

    def test_http_retries_transient_error_and_times_out(self):
        response = unittest.mock.MagicMock()
        response.__enter__.return_value.read.return_value = b"ok"
        with patch.object(cli, "urlopen", side_effect=[URLError("一時失敗"), response]) as request, patch.object(cli.time, "sleep"):
            self.assertEqual(cli.HttpClient(timeout=4).get(cli.SEARCH_URL), "ok")
            self.assertEqual(request.call_count, 2)
            self.assertEqual(request.call_args.kwargs["timeout"], 4)
        error = HTTPError(cli.SEARCH_URL, 404, "Not Found", {}, None)
        with patch.object(cli, "urlopen", side_effect=error) as request, patch.object(cli.time, "sleep"):
            with self.assertRaises(cli.ScheduleError):
                cli.HttpClient().get(cli.SEARCH_URL)
            self.assertEqual(request.call_count, 1)


class ProductionYearTests(unittest.TestCase):
    def setUp(self):
        self.stderr = contextlib.redirect_stderr(io.StringIO())
        self.stderr.__enter__()
        self.addCleanup(self.stderr.__exit__, None, None, None)

    def test_structured_year_accepts_full_width_and_explicit_production_label(self):
        for info, year in (("１９６１　アメリカ", 1961), ("1997　", 1997),
                           ("2046<br>製作：2004年 香港", 2004),
                           ("映画A<br>制作年：１９９８年 米", 1998),
                           ("日本 (1998年製作)", 1998)):
            with self.subTest(info=info):
                self.assertEqual(cli.ProgramDetail(detail(info)).production_year(), year)
        self.assertEqual(cli.ProgramDetail(detail("2024 日本", label="製作年：")).production_year(), 2024)

    def test_unknown_year_does_not_use_story_title_copyright_or_broadcast_year(self):
        for info in ("日本", "不明", "22年 日本", "2001年宇宙の旅", "1998 / 2001 日本", "製作：1998年〜2001年 日本"):
            with self.subTest(info=info):
                self.assertIsNone(cli.ProgramDetail(detail(info)).production_year())
        html = detail("2024 日本").replace("制作：", "再放送日：")
        self.assertIsNone(cli.ProgramDetail(html).production_year())
        self.assertIsNone(cli.ProgramDetail('<h1 class="p-headline__ttl">映画2024年</h1>').production_year())

    def test_conflicting_years_and_error_pages_are_not_accepted(self):
        html = detail("製作：1961年　制作：2000年")
        self.assertIsNone(cli.ProgramDetail(html).production_year())
        html = detail("1961 米").replace("</dl></div>", "</dl><dl><dt>製作年：</dt><dd>2000 日本</dd></dl></div>")
        self.assertIsNone(cli.ProgramDetail(html).production_year())
        with self.assertRaises(cli.ScheduleError):
            cli.ProgramDetail("<html>ご指定のページを表示できません。</html>")

    def test_same_title_on_different_program_urls_keeps_different_years(self):
        client = DetailClient({"a": detail("1961 アメリカ"), "b": detail("2024 日本")})
        result = year_result("a", "b", "a")
        cli.filter_movies(client, result)
        self.assertEqual([item["productionYear"] for item in result["items"]], [1961, 2024, 1961])
        self.assertEqual(client.urls, ["a", "b"])

    def test_known_years_are_cached_by_url_and_unknown_years_are_retried(self):
        with tempfile.TemporaryDirectory() as directory:
            cache_path = Path(directory) / "cache" / "years.json"
            client = DetailClient({"a": detail("1961 米"), "b": detail("不明")})
            result = year_result("a", "b")
            cli.filter_movies(client, result, cache_path)
            self.assertEqual({url: program['productionYear'] for url, program in cli.load_detail_cache(cache_path).items()}, {"a": 1961, "b": None})
            self.assertIsNone(result["items"][1]["productionYear"])
            self.assertTrue(result["coverage"]["warnings"])
            retry = DetailClient({"b": detail("2024 日本")})
            result = year_result("a", "b")
            cli.filter_movies(retry, result, cache_path)
            self.assertEqual(retry.urls, ["b"])
            self.assertEqual([item["productionYear"] for item in result["items"]], [1961, 2024])

    def test_successful_years_are_checkpointed_when_later_request_fails(self):
        with tempfile.TemporaryDirectory() as directory:
            cache_path = Path(directory) / "years.json"
            client = DetailClient({"a": detail("1961 米"), "b": cli.ScheduleError("通信失敗")})
            with self.assertRaises(cli.ScheduleError):
                cli.filter_movies(client, year_result("a", "b"), cache_path)
            self.assertEqual({url: program['productionYear'] for url, program in cli.load_detail_cache(cache_path).items()}, {"a": 1961})

    def test_invalid_cache_is_rejected(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "years.json"
            for value in ("broken", "[]", '{"schemaVersion":1,"years":{"a":true}}',
                          '{"schemaVersion":1,"years":{"a":26}}'):
                path.write_text(value)
                with self.subTest(value=value), self.assertRaises(cli.ScheduleError):
                    cli.load_detail_cache(path)

    def test_cli_fetches_years_by_default_and_can_skip(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "broadcasts.json"
            for skip in (False, True):
                client = DetailClient({"a": detail("1961 米")})
                result = year_result("a")
                with patch.object(cli, "collect", return_value=result), patch.object(cli, "HttpClient", return_value=client):
                    args = ["--month", "2026-11", "--year-cache", "-", "-o", str(path)]
                    if skip:
                        args.append("--skip-production-year")
                    self.assertEqual(cli.main(args), 0)
                self.assertEqual(json.loads(path.read_text())["items"][0]["productionYear"], None if skip else 1961)
                self.assertEqual(client.urls, ["a"])

    def test_cli_preserves_output_when_year_fetch_fails(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "broadcasts.json"
            path.write_text("original")
            client = DetailClient({"a": cli.ScheduleError("詳細取得失敗")})
            with patch.object(cli, "collect", return_value=year_result("a")), patch.object(cli, "HttpClient", return_value=client):
                self.assertEqual(cli.main(["--month", "2026-11", "--year-cache", "-", "-o", str(path)]), 1)
            self.assertEqual(path.read_text(), "original")


class MovieFilterTests(unittest.TestCase):
    def setUp(self):
        self.stderr = contextlib.redirect_stderr(io.StringIO())
        self.stderr.__enter__()
        self.addCleanup(self.stderr.__exit__, None, None, None)

    def test_rejects_series_and_related_programs_in_real_source_patterns(self):
        cases = [
            ("シネマタイム#908 映画『作品A』", "映画／その他", "映画の出演者にインタビュー。", "unconfirmed"),
            ("ダメージ シーズン3 第3話", "ドラマ／海外ドラマ", "", "nonMovieGenre"),
            ("スーパーマン #21 (二)", "映画／洋画", "", "episodicProgram"),
            ("ロケ地探訪 旅めぐり #2", "映画／邦画", "映画のロケ地を巡る紀行番組。", "relatedProgram"),
            ("【新】華◆アニメ「漢化日記」＃１[字]", "映画／洋画", "2019年 中国 全12話 WEBアニメ。", "episodicProgram"),
            ("漢化日記", "映画／洋画", "全12話のWEBアニメ。", "episodicProgram"),
            ("情報番組", "映画／邦画", "", "relatedProgram"),
            ("テレビショッピング", "情報／ショッピング", "", "nonMovieGenre"),
            ("映画紹介", "映画／洋画", "映画紹介番組です。", "relatedProgram"),
            ("舞台A", "劇場／公演", "", "nonMovieGenre"),
        ]
        for title, genre, description, expected in cases:
            with self.subTest(title=title):
                d = cli.ProgramDetail(detail(title=title, genre=genre, description=description))
                self.assertEqual(d.movie_classification(), expected)

    def test_retains_actual_movies_even_with_episode_numbers_or_drama_in_title(self):
        cases = [
            ("映画『リリイ・シュシュのすべて』 #1", "映画／邦画", ""),
            ("韓国映画「作品A」日本語字幕版 #1", "映画／洋画", ""),
            ("[映]映画A #1", "映画／邦画", ""),
            ("劇場版 アニメA #1", "映画／アニメ", "全12話のアニメを映画化。"),
            ("ロッキー5/最後のドラマ", "映画／洋画", ""),
            ("あぶない刑事リターンズ", "映画／邦画", ""),
            ("出演映画・ドラマ一挙放送 作品A THE MOVIE", "映画／邦画", ""),
            ("短編映画A", "映画／邦画", "上映時間12分。"),
        ]
        for title, genre, description in cases:
            with self.subTest(title=title):
                self.assertEqual(cli.ProgramDetail(detail(title=title, genre=genre, description=description)).movie_classification(), "movie")

    def test_missing_genre_or_only_other_category_is_excluded(self):
        html = detail("2024 日本").replace("ジャンル：", "未記載：")
        self.assertEqual(cli.ProgramDetail(html).movie_classification(), "unconfirmed")
        self.assertEqual(cli.ProgramDetail(detail(genre="映画／その他", title="[映]候補A")).movie_classification(), "unconfirmed")

    def test_filter_counts_broadcasts_and_preserves_all_airings_of_movies(self):
        client = DetailClient({"film": detail(), "tv": detail(genre="ドラマ／海外ドラマ"), "unknown": detail(genre="")})
        result = year_result("film", "tv", "film", "unknown")
        cli.filter_movies(client, result)
        self.assertEqual([x["programUrl"] for x in result["items"]], ["film", "film"])
        self.assertEqual(result["filtering"], {"candidateCount": 4, "movieBroadcastCount": 2, "excludedCount": 2,
                                              "excludedByReason": {"nonMovieGenre": 1, "unconfirmed": 1}})
        self.assertEqual(result["items"][0]["sourceGenres"], ["映画"])

    def test_legacy_year_cache_does_not_bypass_movie_verification(self):
        with tempfile.TemporaryDirectory() as directory:
            cache = Path(directory) / "old-cache.json"
            cache.write_text(json.dumps({"schemaVersion": 1, "years": {"tv": 2024}}))
            client = DetailClient({"tv": detail(genre="ドラマ／海外ドラマ")})
            result = year_result("tv")
            cli.filter_movies(client, result, cache)
            self.assertEqual(client.urls, ["tv"])
            self.assertEqual(result["items"], [])
            self.assertEqual(cli.load_detail_cache(cache)["tv"]["classification"], "nonMovieGenre")

    def test_cached_series_remains_excluded_and_skip_year_still_filters(self):
        with tempfile.TemporaryDirectory() as directory:
            cache = Path(directory) / "cache.json"
            client = DetailClient({"tv": detail(genre="ドラマ／海外ドラマ"), "film": detail()})
            cli.filter_movies(client, year_result("tv", "film"), cache)
            cached_client = DetailClient({})
            result = year_result("tv", "film")
            cli.filter_movies(cached_client, result, cache, include_year=False)
            self.assertEqual([x["programUrl"] for x in result["items"]], ["film"])
            self.assertIsNone(result["items"][0]["productionYear"])
            self.assertEqual(cached_client.urls, [])

    def test_missing_program_page_is_excluded_but_network_error_is_not_hidden(self):
        http_error = HTTPError(cli.BASE_URL, 404, "Not Found", {}, None)
        failure = cli.ScheduleError("HTTP 404")
        failure.__cause__ = http_error
        result = year_result("missing")
        cli.filter_movies(DetailClient({"missing": failure}), result)
        self.assertEqual(result["items"], [])
        self.assertEqual(result["filtering"]["excludedByReason"], {"unavailable": 1})
        with self.assertRaises(cli.ScheduleError):
            cli.filter_movies(DetailClient({"missing": cli.ScheduleError("通信失敗")}), year_result("missing"))

    def test_cli_skip_year_cannot_include_series(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "movies.json"
            client = DetailClient({"tv": detail(genre="ドラマ／海外ドラマ")})
            with patch.object(cli, "collect", return_value=year_result("tv")), patch.object(cli, "HttpClient", return_value=client):
                self.assertEqual(cli.main(["--month", "2026-11", "--detail-cache", "-", "--skip-production-year", "-o", str(path)]), 0)
            self.assertEqual(json.loads(path.read_text())["items"], [])


if __name__ == "__main__":
    unittest.main()
