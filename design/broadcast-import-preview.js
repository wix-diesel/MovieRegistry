(() => {
  const tmdbMovies = new Map([
    [346, '七人の侍'], [157336, 'インターステラー'], [550, 'ファイト・クラブ'], [603, 'マトリックス'],
    [872, '雨に唄えば'], [1398, 'ストーカー'], [766, '死霊のはらわた'], [78, 'ブレードランナー'],
  ]);
  const tmdbIdsByTitle = new Map([['ブルーベルベット', 793], ...[...tmdbMovies].map(([id, title]) => [title, id])]);
  const sampleName = 'bs-cs-2026-12.json';
  const movieIds = Array.from({ length: 90 }, (_, index) => 1853 + index);
  const sampleItems = [
    { movieId: 1853 }, { tmdbId: 346 },
    { title: '冬の灯台', productionYear: 1987 }, { tmdbId: 157336 },
    { title: '波の向こうへ', productionYear: 1992 },
    ...[550, 603, 872, 1398, 766, 78].map(tmdbId => ({ tmdbId })),
    ...movieIds.slice(1).map(movieId => ({ movieId })),
  ].map((movie, index) => {
    const day = 14 + Math.floor(index / 10);
    const hour = 10 + index % 10;
    return {
      ...movie, band: index % 3 === 0 ? 'CS' : 'BS',
      channelName: index % 3 === 0 ? 'ムービープラス' : 'WOWOWシネマ',
      startsAt: `2026-12-${day}T${hour}:00:00+09:00`, endsAt: `2026-12-${day}T${hour + 2}:00:00+09:00`,
    };
  });
  const storageKey = 'movie-registry-broadcast-design-jobs';
  const dateFormatter = new Intl.DateTimeFormat('ja-JP', {
    timeZone: 'Asia/Tokyo', year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
  });

  function element(tag, label, className) {
    const node = document.createElement(tag);
    node.textContent = label;
    if (className) node.className = className;
    return node;
  }

  function date(value) {
    const node = element('time', dateFormatter.format(new Date(value)));
    node.dateTime = new Date(value).toISOString();
    return node;
  }

  function link(href, label) {
    const node = element('a', label, 'table-link');
    node.href = href;
    return node;
  }

  function chip(label, tone = '') {
    return element('span', label, `status-chip ${tone}`);
  }

  function tableRow(...values) {
    const row = document.createElement('tr');
    for (const value of values) {
      const cell = row.insertCell();
      cell.append(value);
    }
    return row;
  }

  function fill(scope, values) {
    for (const target of scope.querySelectorAll('[data-import-value]')) {
      if (Object.hasOwn(values, target.dataset.importValue)) target.replaceChildren(values[target.dataset.importValue]);
    }
  }

  function parseItems(text) {
    let items;
    try { ({ items } = JSON.parse(text) ?? {}); }
    catch { throw new Error('JSONの構文を確認してください。'); }
    if (!Array.isArray(items) || items.length < 1 || items.length > 500) {
      throw new Error('itemsに1〜500件の放送予定を指定してください。');
    }
    return items.map((item, index) => {
      const { movieId, tmdbId, title } = item ?? {};
      const ids = [movieId, tmdbId].filter(id => id != null);
      if (ids.length > 1 || ids.some(id => !Number.isSafeInteger(id) || id < 1)) {
        throw new Error(`${index + 1}行目のmovieIdまたはtmdbIdのどちらか一方を正の整数で指定してください。`);
      }
      if (!ids.length && !(typeof title === 'string' && title.trim())) {
        throw new Error(`${index + 1}行目に映画IDまたは作品名（title）を指定してください。`);
      }
      const band = item.band?.toString().trim().toUpperCase();
      const channelName = typeof item.channelName === 'string' ? item.channelName.trim() : '';
      if (!['BS', 'CS'].includes(band) || !channelName) throw new Error(`${index + 1}行目の放送種別と放送局を確認してください。`);
      const validDate = value => typeof value === 'string' && /T.+(?:Z|[+-]\d{2}:\d{2})$/.test(value) && Number.isFinite(Date.parse(value));
      if (!validDate(item.startsAt) || !validDate(item.endsAt) || Date.parse(item.startsAt) >= Date.parse(item.endsAt)) {
        throw new Error(`${index + 1}行目の開始・終了日時をタイムゾーン付きで指定し、終了を開始より後にしてください。`);
      }
      return { ...item, band, channelName };
    });
  }

  function resolveRows(items, catalog, tmdb) {
    const seen = new Set();
    return items.map((item, index) => {
      const { movieId, tmdbId, band, channelName, startsAt, endsAt, productionYear } = item;
      const jsonTitle = typeof item.title === 'string' ? item.title.trim() : '';
      const lookupId = tmdbId ?? tmdbIdsByTitle.get(jsonTitle);
      const localId = movieId ?? (lookupId === 793 ? 1853 : null);
      const knownMovie = movieIds.includes(localId);
      const tmdbTitle = tmdbMovies.get(lookupId);
      const title = localId === 1853 ? 'ブルーベルベット' : tmdbTitle || jsonTitle;
      const row = { index: index + 1, movieId, tmdbId, band, channelName, startsAt, endsAt, title };
      const skip = reason => ({ ...row, status: 'skipped', reason });
      let movieSource;
      if (!knownMovie) {
        if (movieId != null) return skip('指定した映画IDがMovieRegistryに存在しません');
        if (catalog === 'skip') return skip('MovieRegistryに映画が未登録');
        if (tmdbTitle) movieSource = 'TMDB';
        else if (tmdb === 'skip') return skip('TMDBに作品が見つかりません');
        else if (!jsonTitle) return skip('JSONに作品名（title）がありません');
        else movieSource = 'JSON';
      }
      const movieKey = knownMovie ? localId : tmdbTitle ? `tmdb:${lookupId}` : JSON.stringify([jsonTitle, productionYear ?? null]);
      const key = JSON.stringify([movieKey, band, channelName.toLowerCase(), Date.parse(startsAt)]);
      if (seen.has(key)) return skip('放送予定が重複');
      seen.add(key);
      return { ...row, status: 'registered', movieSource, movieKey };
    });
  }

  function newMovies(rows) {
    return [...new Map(rows.filter(row => row.movieSource).map(row => [row.movieKey, row])).values()];
  }

  const count = value => `${value}件`;
  const totals = rows => ({
    total: count(rows.length), registered: count(rows.filter(row => row.status === 'registered').length),
    skipped: count(rows.filter(row => row.status === 'skipped').length), movies: count(newMovies(rows).length),
  });
  const isDone = job => Date.now() >= job.completed;
  const jobStatus = job => isDone(job) ? chip('処理完了', 'good') : chip('処理待ち', 'warn');
  const broadcastResultUrl = id => `settings_movie_broadcasts_result.html?job=${encodeURIComponent(id)}`;
  const movieResultUrl = id => `settings_movie_register_result.html?broadcast=${encodeURIComponent(id)}`;
  const sampleJob = {
    id: 'sample', source: sampleName, created: Date.parse('2026-12-13T18:40:00+09:00'),
    completed: Date.parse('2026-12-13T18:42:00+09:00'), catalog: 'register', tmdb: 'register',
    rows: resolveRows(sampleItems, 'register', 'register'),
  };

  function savedJobs() {
    try { return JSON.parse(localStorage.getItem(storageKey) ?? '[]'); }
    catch { return []; }
  }

  const jobs = () => [...savedJobs(), sampleJob];
  const findJob = id => jobs().find(job => job.id === id);

  function broadcastRow(row, preview) {
    const id = row.movieId != null ? `MovieRegistry ${row.movieId}` : row.tmdbId != null ? `TMDB ${row.tmdbId}` : '作品名で指定';
    const movie = element('span', row.title || id);
    if (row.title) movie.append(element('small', id, 'import-cell-note'));
    const schedule = document.createElement('span');
    const end = element('small', '〜 ', 'import-cell-note');
    end.append(date(row.endsAt));
    schedule.append(date(row.startsAt), end);
    const skipped = row.status === 'skipped';
    const status = skipped ? (preview ? 'スキップ予定' : 'スキップ') : (preview ? '登録予定' : '登録');
    const result = document.createElement('span');
    result.append(chip(status, skipped ? 'warn' : 'good'));
    if (row.reason) result.append(element('small', row.reason, 'import-cell-note'));
    if (row.movieSource) {
      const verb = preview ? '映画も新規登録' : '映画も新規登録済み';
      result.append(element('small', `${verb}（${row.movieSource}）`, 'import-cell-note'));
    }
    return tableRow(row.index, movie, `${row.band} / ${row.channelName}`, schedule, result);
  }

  function pagedTable(scope, toRow) {
    const body = scope.querySelector('[data-import-rows]');
    const previous = scope.querySelector('[data-import-prev]');
    const next = scope.querySelector('[data-import-next]');
    const pageLabel = scope.querySelector('[data-import-page]');
    const pageSize = 10;
    let rows = [];
    let page = 0;
    function render() {
      const start = page * pageSize;
      const end = Math.min(start + pageSize, rows.length);
      body.replaceChildren(...rows.slice(start, end).map(toRow));
      previous.disabled = page === 0;
      next.disabled = end >= rows.length;
      pageLabel.textContent = rows.length ? `${rows.length}件中 ${start + 1}〜${end}件` : '';
      pageLabel.parentElement.hidden = rows.length <= pageSize;
    }
    previous.addEventListener('click', () => { page -= 1; render(); });
    next.addEventListener('click', () => { page += 1; render(); });
    return items => { rows = items; page = 0; render(); };
  }

  const management = document.querySelector('#broadcast-navigation');
  if (management) {
    const form = document.querySelector('#broadcast-json-form');
    const { json, file, catalog, tmdb } = form.elements;
    const error = document.querySelector('#broadcast-input-error');
    const preview = document.querySelector('#broadcast-json-preview');
    const renderPreview = pagedTable(preview, row => broadcastRow(row, true));
    const historyBody = document.querySelector('#broadcast-history-rows');
    const historyStatus = document.querySelector('#broadcast-history-status');
    let source = '貼り付け入力';
    let rows = [];

    function invalidate() {
      preview.hidden = true;
      error.hidden = true;
    }

    function showError(message) {
      error.textContent = message;
      error.hidden = false;
    }

    function updatePolicy() {
      const disabled = catalog.value === 'skip';
      document.querySelector('#broadcast-tmdb-policy').disabled = disabled;
      document.querySelector('#broadcast-tmdb-help').textContent = disabled
        ? '「映画も新規登録する」を選ぶと設定できます。'
        : 'JSONから登録するには作品名が必要です。作品名がない行はスキップします。';
    }

    function renderHistory() {
      historyBody.replaceChildren(...jobs().map(job => {
        const result = totals(job.rows);
        const done = isDone(job);
        return tableRow(date(job.created), job.source, jobStatus(job),
          done ? `${result.registered}登録 / ${result.skipped}スキップ` : `${result.total}受付`, done ? result.movies : '—',
          link(broadcastResultUrl(job.id), done ? '結果を見る' : '状況を見る'));
      }));
    }

    const modeButtons = [...management.querySelectorAll('button')];
    function selectFromHash() {
      const target = location.hash.slice(1) || 'broadcast-manual';
      modeButtons.find(button => button.getAttribute('aria-controls') === target)?.click();
    }
    management.addEventListener('change', () => {
      const mode = management.querySelector('[aria-pressed="true"]').getAttribute('aria-controls');
      if ((location.hash.slice(1) || 'broadcast-manual') !== mode) history.replaceState(null, '', `#${mode}`);
      if (mode === 'broadcast-history') renderHistory();
    });
    window.addEventListener('hashchange', selectFromHash);
    selectFromHash();
    updatePolicy();

    document.querySelector('#broadcast-history-refresh').addEventListener('click', () => {
      renderHistory();
      historyStatus.textContent = '登録履歴を更新しました。';
    });
    document.querySelector('#broadcast-example').addEventListener('click', () => {
      invalidate();
      file.value = '';
      json.value = JSON.stringify({ items: sampleItems }, null, 2);
      source = sampleName;
      json.focus();
      json.setSelectionRange(0, 0);
    });
    json.addEventListener('input', () => {
      source = '貼り付け入力';
      file.value = '';
      invalidate();
    });
    file.addEventListener('change', async () => {
      const selected = file.files[0];
      if (!selected) return;
      invalidate();
      json.value = '';
      source = selected.name;
      if (selected.size > 1024 * 1024) {
        showError('JSONファイルは1MB以下にしてください。');
        return;
      }
      try {
        const content = await selected.text();
        if (file.files[0] === selected) json.value = content;
      } catch {
        if (file.files[0] === selected) showError('JSONファイルを読み込めませんでした。');
      }
    });
    form.addEventListener('change', event => {
      if (!['catalog', 'tmdb'].includes(event.target.name)) return;
      updatePolicy();
      invalidate();
    });
    form.addEventListener('submit', event => {
      event.preventDefault();
      invalidate();
      try { rows = resolveRows(parseItems(json.value), catalog.value, tmdb.value); }
      catch (issue) { showError(issue.message); return; }
      fill(preview, totals(rows));
      renderPreview(rows);
      preview.hidden = false;
      document.querySelector('#broadcast-preview-heading').focus();
    });
    document.querySelector('#broadcast-submit').addEventListener('click', () => {
      const created = Date.now();
      const job = { id: crypto.randomUUID(), source, created, completed: created + 3500,
        catalog: catalog.value, tmdb: tmdb.value, rows };
      try { localStorage.setItem(storageKey, JSON.stringify([job, ...savedJobs()])); }
      catch { showError('登録履歴を保存できませんでした。'); error.scrollIntoView({ block: 'nearest' }); return; }
      invalidate();
      modeButtons[2].click();
      historyStatus.textContent = '登録ジョブを受け付けました。あとからこの履歴で結果を確認できます。';
      document.querySelector('#broadcast-history-heading').focus();
    });
  }

  const broadcastResult = document.querySelector('#broadcast-result');
  const query = new URLSearchParams(location.search);
  if (broadcastResult) {
    const job = findJob(query.get('job') ?? 'sample');
    if (!job) broadcastResult.querySelector('[data-import-missing]').hidden = false;
    else {
      const results = broadcastResult.querySelector('[data-import-results]');
      const filters = results.querySelector('[data-import-filter]');
      const renderRows = pagedTable(results, row => broadcastRow(row, false));
      function renderFilter() {
        const status = filters.querySelector('[aria-pressed="true"]').value;
        const rows = status === 'all' ? job.rows : job.rows.filter(row => row.status === status);
        renderRows(rows);
        results.querySelector('[data-import-table]').hidden = !rows.length;
        results.querySelector('[data-import-empty]').hidden = Boolean(rows.length);
      }
      const movieLink = broadcastResult.querySelector('[data-import-movie-link]');
      function renderResult() {
        const done = isDone(job);
        fill(document, {
          ...totals(job.rows), source: job.source, status: jobStatus(job), created: date(job.created),
          completed: done ? date(job.completed) : '—', catalogPolicy: job.catalog === 'skip' ? 'スキップ' : '映画も新規登録',
          tmdbPolicy: job.catalog === 'skip' ? '—' : job.tmdb === 'skip' ? 'スキップ' : 'JSONの作品情報で登録',
        });
        broadcastResult.querySelector('[data-import-overview]').hidden = false;
        broadcastResult.querySelector('[data-import-counts]').hidden = !done;
        broadcastResult.querySelector('[data-import-movie-actions]').hidden = !done || newMovies(job.rows).length === 0;
        results.hidden = !done;
        if (done) renderFilter();
      }
      movieLink.href = movieResultUrl(job.id);
      broadcastResult.querySelector('[data-import-refresh]').hidden = false;
      broadcastResult.querySelector('[data-import-refresh]').addEventListener('click', renderResult);
      filters.addEventListener('change', renderFilter);
      renderResult();
    }
  }

  const movieHistory = document.querySelector('#broadcast-movie-history-rows');
  if (movieHistory) {
    function renderMovieHistory() {
      movieHistory.replaceChildren(...jobs().filter(job => isDone(job) && newMovies(job.rows).length).map(job => {
        const origin = link(broadcastResultUrl(job.id), '放送予定のJSON一括登録');
        origin.append(element('small', job.source, 'import-cell-note'));
        return tableRow(date(job.created), date(job.completed), origin, count(newMovies(job.rows).length),
          jobStatus(job), link(movieResultUrl(job.id), '結果を見る'));
      }));
    }
    document.querySelector('#movie-register-history button[data-feedback]').addEventListener('click', renderMovieHistory);
    renderMovieHistory();
  }

  const movieResult = document.querySelector('#broadcast-movie-result');
  if (movieResult && query.has('broadcast')) {
    document.querySelector('#default-movie-result').hidden = true;
    movieResult.hidden = false;
    const job = findJob(query.get('broadcast'));
    const movies = job && isDone(job) ? newMovies(job.rows) : [];
    document.querySelector('#movie-result-source').textContent = job?.source ?? '';
    if (!movies.length) movieResult.querySelector('[data-import-missing]').hidden = false;
    else {
      fill(movieResult, { ...totals(job.rows), completed: date(job.completed), status: jobStatus(job) });
      movieResult.querySelector('[data-import-broadcast-link]').href = broadcastResultUrl(job.id);
      movieResult.querySelector('[data-import-rows]').replaceChildren(...movies.map(movie =>
        tableRow(movie.title, movie.tmdbId ?? '—', movie.movieSource, chip('登録済み', 'good'))));
      movieResult.querySelector('[data-import-overview]').hidden = false;
      movieResult.querySelector('[data-import-results]').hidden = false;
    }
  }
})();
