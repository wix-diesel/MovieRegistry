const designs = {
  theater: { letter: 'A', name: 'シアター' },
  archive: { letter: 'B', name: 'アーカイブ' },
  program: { letter: 'C', name: 'プログラム' },
};

const query = new URLSearchParams(location.search);
const adoptedPage = document.body.dataset.cinemaPage;
const requestedDesign = query.get('design');
const design = adoptedPage ? 'theater' : Object.keys(designs).find(key => key === requestedDesign) ?? 'theater';
const page = (adoptedPage ?? query.get('page')) === 'detail' ? 'detail' : 'top';
const isDetail = page === 'detail';
const isCinemaDetail = adoptedPage === 'detail';
const detail = catalog.detail;
const featured = catalog.movies.find(movie => movie.id === detail.id);
const currentAppPath = adoptedPage ? document.body.dataset.livePath : isDetail ? `/movies/${detail.id}` : '/top';

const iconPaths = {
  film: '<rect x="3" y="4" width="18" height="16" rx="2"/><path d="M7 4v16M17 4v16M3 9h4m-4 6h4m10-6h4m-4 6h4"/>',
  home: '<path d="m3 10 9-7 9 7v9a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1z"/><path d="M9 20v-6h6v6"/>',
  stack: '<rect x="3" y="4" width="15" height="13" rx="2"/><path d="M21 8v10a3 3 0 0 1-3 3H7"/>',
  person: '<circle cx="12" cy="8" r="3.5"/><path d="M5 21v-2a5 5 0 0 1 5-5h4a5 5 0 0 1 5 5v2"/>',
  heart: '<path d="M20.8 4.8a5 5 0 0 0-7.1 0L12 6.5l-1.7-1.7a5 5 0 0 0-7.1 7.1l1.7 1.7L12 21l7.1-7.4 1.7-1.7a5 5 0 0 0 0-7.1Z"/>',
  box: '<rect x="4" y="7" width="16" height="13" rx="2"/><path d="M3 4h18m-12 8h6"/>',
  chart: '<path d="M3 4v16h18M8 16v-4m5 4V8m5 8V5"/>',
  search: '<circle cx="10.5" cy="10.5" r="6"/><path d="m15 15 5 5"/>',
  bell: '<path d="M18 8a6 6 0 0 0-12 0c0 6-2 6-2 8h16c0-2-2-2-2-8m-8 11a2 2 0 0 0 4 0"/>',
  settings: '<circle cx="12" cy="12" r="3"/><path d="m10 3-.6 2.3-1.6.9-2.3-.7-2 3.4 1.6 1.7v1.8L3.5 14l2 3.5 2.3-.6 1.6.9.6 2.2h4l.6-2.2 1.6-.9 2.3.6 2-3.5-1.6-1.6v-1.8l1.6-1.7-2-3.4-2.3.7-1.6-.9L14 3z"/>',
  play: '<path d="m8 5 12 7-12 7z"/>',
  arrow: '<path d="M4 12h15m-6-6 6 6-6 6"/>',
  left: '<path d="m15 6-6 6 6 6"/>',
  right: '<path d="m9 6 6 6-6 6"/>',
  down: '<path d="m6 9 6 6 6-6"/>',
  external: '<path d="M13 5h6v6m0-6-9 9m7-1v6H5V7h6"/>',
  edit: '<path d="m14 6 4 4M4 20l4.5-1 11-11a2.8 2.8 0 0 0-4-4l-11 11z"/>',
  check: '<path d="m4 12 5 5L20 6"/>',
  plus: '<path d="M12 5v14M5 12h14"/>',
  screen: '<rect x="3" y="5" width="18" height="12" rx="2"/><path d="M8 21h8m-4-4v4"/>',
  star: '<path d="m12 3 2.7 5.7 6.3.8-4.6 4.5 1.1 6.4-5.5-3.1-5.5 3.1 1.1-6.4L3 9.5l6.3-.8L12 3Z"/>',
  menu: '<path d="M4 6h16M4 12h16M4 18h16"/>',
  close: '<path d="m6 6 12 12M18 6 6 18"/>',
};

const icon = name => `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${iconPaths[name]}</svg>`;
const escapeHtml = text => String(text).replace(/[&<>"']/g, character => ({
  '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;',
})[character]);
const designUrl = (targetDesign = design, targetPage = page) => adoptedPage
  ? targetPage === 'detail' ? 'movie_detail.html' : 'main.html'
  : `?design=${targetDesign}&amp;page=${targetPage}`;
const appUrl = path => `${catalog.origin}${path}`;
const appAttributes = 'target="_blank" rel="noopener noreferrer"';
const assetUrl = asset => `${adoptedPage ? 'dark-refresh/' : ''}media/${asset}.jpg`;

const adoptedLinks = {
  '/top': 'main.html',
  '/movies': 'movies.html',
  '/movies/1853': 'movie_detail.html',
  '/movies/1853/edit': 'movie_edit.html',
  '/movies/1853#watch-options': 'movie_broadcast_dialog.html',
  '/series': 'series.html',
  '/people': 'people.html',
  '/persons/5592': 'person_detail.html',
  '/wishlist': 'wishlist.html',
  '/owned': 'owned.html',
  '/dashboard': 'dashboard.html',
  '/settings': 'settings.html',
  '/user-settings': 'user_settings.html',
};
const localPage = path => adoptedPage ? adoptedLinks[path] : undefined;
const pageLink = path => `href="${localPage(path) ?? appUrl(path)}" ${localPage(path) ? '' : appAttributes}`;

function comparisonBar() {
  const designLinks = Object.entries(designs).map(([key, option]) => `
    <a href="${designUrl(key)}" ${key === design ? 'aria-current="true"' : ''}><b>${option.letter}</b> ${option.name}</a>
  `).join('');
  return `<div class="comparison-bar">
    <div class="comparison-inner">
      <span class="comparison-label">デザイン比較</span>
      <nav class="design-switch" aria-label="デザイン案">${designLinks}</nav>
      <nav class="page-switch" aria-label="比較するページ">
        <a href="${designUrl(design, 'top')}" ${!isDetail ? 'aria-current="page"' : ''}>トップ</a>
        <a href="${designUrl(design, 'detail')}" ${isDetail ? 'aria-current="page"' : ''}>映画詳細</a>
      </nav>
    </div>
  </div>`;
}

const menus = [
  ['トップ', '/top', 'home'],
  ['映画', '/movies', 'film'],
  ['シリーズ', '/series', 'stack'],
  ['人物', '/people', 'person'],
  ['ほしい', '/wishlist', 'heart'],
  ['所有', '/owned', 'box'],
  ['ダッシュボード', '/dashboard', 'chart'],
];

function menuLinks() {
  return menus.map(([label, path, symbol]) => {
    const active = path === (document.body.dataset.active ?? (isDetail ? '/movies' : '/top'));
    const link = path === '/top' ? `href="${designUrl(design, 'top')}"` : pageLink(path);
    return `<a ${link} ${active ? 'aria-current="page"' : ''}>
      ${icon(symbol)}<span>${label}</span>
    </a>`;
  }).join('');
}

function brand() {
  return `<a class="brand" href="${designUrl(design, 'top')}" aria-label="Movie Registry トップ">
    <span class="brand-symbol">${icon('film')}</span><span>Movie<span class="brand-space"> </span>Registry</span>
  </a>`;
}

function header() {
  return `<header class="site-header">
    <div class="site-header-inner">
      <button class="icon-button mobile-menu-button" aria-label="メニュー" aria-controls="main-navigation" aria-expanded="false" type="button">${icon('menu')}</button>
      ${brand()}
      <nav class="main-navigation" id="main-navigation" aria-label="メインメニュー">
        ${menuLinks()}
        <a class="mobile-settings-link" ${pageLink('/settings')}>${icon('settings')}<span>設定</span></a>
      </nav>
      <div class="header-tools">
        <form class="search" action="${localPage('/movies') ?? appUrl('/movies')}" ${adoptedPage ? '' : 'target="_blank" rel="noopener"'}>
          <button type="submit" aria-label="映画を検索">${icon('search')}</button>
          <input name="q" type="search" aria-label="映画を検索" placeholder="映画を検索">
        </form>
        <button class="icon-button notifications" type="button" aria-label="通知" title="通知" disabled>${icon('bell')}</button>
        <a class="icon-button settings" ${pageLink('/settings')} ${document.body.dataset.active === '/settings' ? 'aria-current="true"' : ''} aria-label="設定" title="設定">${icon('settings')}</a>
        <details class="account">
          <summary class="icon-button" aria-label="アカウント" title="アカウント">${icon('person')}</summary>
          <div class="account-menu">
            <a ${pageLink('/user-settings')}>ユーザー設定</a>
            <button type="button" data-dialog="account">ログアウト</button>
          </div>
        </details>
      </div>
    </div>
  </header>`;
}

function footer() {
  const imageCredit = document.body.dataset.imageCredit ?? 'TMDB';
  return `<footer class="site-footer">
    ${brand()}
    <div class="footer-links">
      ${adoptedPage ? '<a href="index.html">デザイン一覧</a>' : ''}
      ${currentAppPath ? `<a href="${appUrl(currentAppPath)}" ${appAttributes}>元の画面を開く ${icon('external')}</a>` : ''}
    </div>
    <p>カタログは ${catalog.observed} のローカルアプリを参照。画像提供 ${escapeHtml(imageCredit)}。</p>
  </footer>`;
}

function image(asset, className = '', eager = false) {
  return `<img src="${assetUrl(asset)}" alt="" class="${className}" ${eager ? '' : 'loading="lazy"'} decoding="async">`;
}

function portrait(person) {
  if (person.asset) return `<span class="portrait">${image(person.asset)}</span>`;
  return `<span class="portrait placeholder" title="画像未登録">${icon('person')}</span>`;
}

function movieCard(movie) {
  const isPreviewMovie = movie.id === detail.id;
  return `<a class="movie-card" href="${isPreviewMovie ? designUrl(design, 'detail') : appUrl(`/movies/${movie.id}`)}" ${isPreviewMovie ? '' : appAttributes}>
    <span class="movie-art">${image(movie.asset)}</span>
    <span class="movie-identification">
      <strong>${escapeHtml(movie.title)}</strong>
      ${movie.originalTitle !== movie.title ? `<span class="movie-original">${escapeHtml(movie.originalTitle)}</span>` : ''}
    </span>
    <span class="movie-year">${movie.year}</span>
    <span class="movie-arrow">${icon(isPreviewMovie ? 'arrow' : 'external')}</span>
  </a>`;
}

function personCard(person) {
  return `<a class="person-card" ${pageLink(`/persons/${person.id}`)}>
    ${portrait(person)}
    <span class="person-name"><strong>${escapeHtml(person.name)}</strong>${person.role ? `<small>${escapeHtml(person.role)}</small>` : ''}</span>
    <span class="person-arrow">${icon('right')}</span>
  </a>`;
}

const listLink = (text, path) => `<a class="section-link" ${pageLink(path)}>${text} ${icon('arrow')}</a>`;

function scrollerButtons(id) {
  return `<div class="scroller-buttons">
    <button class="icon-button" type="button" data-scroll="-1" aria-controls="${id}" aria-label="前へ">${icon('left')}</button>
    <button class="icon-button" type="button" data-scroll="1" aria-controls="${id}" aria-label="次へ">${icon('right')}</button>
  </div>`;
}

function recentMovies() {
  const canScroll = design === 'theater';
  return `<section class="recent-movies" aria-labelledby="recent-movies-title">
    <div class="section-heading">
      <h2 id="recent-movies-title">最近追加された映画</h2>
      <div class="section-tools">${listLink('映画一覧', '/movies')}${canScroll ? scrollerButtons('recent-movies-list') : ''}</div>
    </div>
    ${design === 'archive' ? '<div class="movie-table-heading" aria-hidden="true"><span>作品名</span><span>公開年</span></div>' : ''}
    <ul class="movie-list ${canScroll ? 'scroller' : ''}" id="recent-movies-list">
      ${catalog.movies.map(movie => `<li>${movieCard(movie)}</li>`).join('')}
    </ul>
  </section>`;
}

function recentPeople() {
  const canScroll = design === 'theater';
  return `<section class="recent-people" aria-labelledby="recent-people-title">
    <div class="section-heading">
      <h2 id="recent-people-title">最近追加された人物</h2>
      <div class="section-tools">${listLink('人物一覧', '/people')}${canScroll ? scrollerButtons('recent-people-list') : ''}</div>
    </div>
    <ul class="people-list ${canScroll ? 'scroller' : ''}" id="recent-people-list">
      ${catalog.people.map(person => `<li>${personCard(person)}</li>`).join('')}
    </ul>
  </section>`;
}

function theaterTop() {
  return `<main id="main" class="page-width top-theater">
    <section class="top-hero">
      ${image(detail.images[0].asset, 'top-hero-image', true)}
      <div class="top-hero-content">
        <p class="eyebrow">最近の追加作品から</p>
        <h1>${featured.title}</h1>
        <p class="top-original">${featured.originalTitle}</p>
        <p class="hero-meta">${featured.year}年 <span></span> ${detail.runtime} <span></span> 監督 ${detail.director}</p>
        <a class="button primary" href="${designUrl(design, 'detail')}">作品詳細を見る ${icon('arrow')}</a>
      </div>
    </section>
    ${recentMovies()}
    ${recentPeople()}
  </main>`;
}

function archiveTop() {
  return `<main id="main" class="page-width top-archive">
    <header class="page-heading"><h1>最近の追加</h1>
      <p><a href="#recent-movies-title">映画 ${catalog.movies.length}件</a><span></span><a href="#recent-people-title">人物 ${catalog.people.length}件</a></p>
    </header>
    <div class="home-columns">
      ${recentMovies()}
      <aside class="home-aside">
        <a class="archive-spotlight" href="${designUrl(design, 'detail')}">
          ${image(detail.images[1].asset, '', true)}
          <span class="spotlight-text"><span>最近の追加作品から</span><strong>${featured.title}</strong><small>${featured.originalTitle} · ${featured.year}</small></span>
          <span class="spotlight-arrow">${icon('arrow')}</span>
        </a>
        ${recentPeople()}
      </aside>
    </div>
  </main>`;
}

function programTop() {
  return `<main id="main" class="page-width top-program">
    <header class="page-heading">
      <h1>最近の追加</h1>
      <p><a href="#recent-movies-title">映画 ${catalog.movies.length}件</a><span></span><a href="#recent-people-title">人物 ${catalog.people.length}件</a></p>
    </header>
    <div class="home-columns">${recentMovies()}${recentPeople()}</div>
  </main>`;
}

function breadcrumbs() {
  return `<nav class="breadcrumbs" aria-label="パンくずリスト">
    <a href="${designUrl(design, 'top')}">トップ</a>${icon('right')}
    <a ${pageLink('/movies')}>映画</a>${icon('right')}
    <span aria-current="page">${featured.title}</span>
  </nav>`;
}

const detailSections = [
  ['movie-overview', 'あらすじ'],
  ['watch-options', '配信・放送予定'],
  ['my-record', '評価・メモ'],
  ['movie-cast', 'キャスト'],
  ['movie-staff', 'スタッフ'],
];

function detailNav() {
  return `<nav class="detail-nav" aria-label="作品内の移動">
    ${detailSections.map(([id, label], index) => `<a href="#${id}" ${index === 0 ? 'class="active"' : ''}>${label}</a>`).join('')}
  </nav>`;
}

function stillGallery(first = 0) {
  return `<div class="still-gallery" data-gallery data-index="${first}" role="group" aria-label="作品画像">
    <img class="viewing-still" src="${assetUrl(detail.images[first].asset)}" alt="${featured.title}の場面写真 ${first + 1}" decoding="async">
    <div class="gallery-buttons">
      <button type="button" class="icon-button" data-gallery-step="-1" aria-label="前の画像">${icon('left')}</button>
      <span aria-live="polite"><span data-gallery-count>${first + 1}</span> / ${detail.images.length}</span>
      <button type="button" class="icon-button" data-gallery-step="1" aria-label="次の画像">${icon('right')}</button>
    </div>
  </div>`;
}

function metadata() {
  return `<dl class="metadata">
    <div><dt>制作年</dt><dd>${featured.year}年</dd></div>
    <div><dt>上映時間</dt><dd>${detail.runtime}</dd></div>
    <div><dt>制作国</dt><dd>${detail.country}</dd></div>
    <div><dt>使用言語</dt><dd>${detail.language}</dd></div>
    <div class="director"><dt>監督</dt><dd><a ${pageLink('/persons/5592')}>${detail.director}</a></dd></div>
  </dl>`;
}

function detailTitle() {
  return `<div class="detail-title">
    <div><h1>${featured.title}</h1><p class="original-title" lang="en">${featured.originalTitle}</p></div>
    ${isCinemaDetail ? '' : `<a class="button quiet edit-button" ${pageLink(`/movies/${detail.id}/edit`)}>${icon('edit')}作品を編集</a>`}
  </div>`;
}

function actions() {
  return `<div class="detail-actions">
    <a class="button primary" href="#watch-options">${icon('play')}視聴方法を見る</a>
    <button class="button quiet" type="button" data-state="wishlist" aria-pressed="false">${icon('heart')}<span>ほしい</span></button>
    <button class="button quiet" type="button" data-state="owned" aria-pressed="false">${icon('box')}<span>未所有</span></button>
    ${isCinemaDetail ? '' : `<details class="external-links">
      <summary class="button quiet">${icon('external')}外部リンク</summary>
      <div class="external-menu">
        <a href="${detail.watchUrl.split('/watch?')[0]}" ${appAttributes}>TMDB ${icon('external')}</a>
        <p>IMDb・Wikipedia・allcinema・オールムービー・Rotten Tomatoes・Metacritic</p>
        <a href="${appUrl(currentAppPath)}" ${appAttributes}>元の画面で開く ${icon('external')}</a>
      </div>
    </details>`}
  </div>`;
}

function overview() {
  return `<section class="content-section overview" id="movie-overview">
    <h2>あらすじ</h2><p>${detail.overview}</p>
  </section>`;
}

function watchOptions() {
  return `<section class="content-section watch-options" id="watch-options">
    <div class="section-heading"><h2>視聴方法</h2><span class="muted">日本</span></div>
    <div class="watch-grid">
      <section class="watch-card streaming">
        <h3>${icon('play')}配信サービス</h3>
        <ul>${detail.providers.map(provider => `
          <li><a href="${detail.watchUrl}" ${appAttributes}>${image(provider.asset)}<span><strong>${provider.name}</strong><small>${provider.offer}</small></span>${icon('external')}</a></li>
        `).join('')}</ul>
        <p class="muted attribution">情報提供 TMDB / JustWatch</p>
      </section>
      <section class="watch-card schedule">
        <h3>${icon('screen')}BS・CS 放送予定 <small>0件</small></h3>
        <p class="muted">${detail.broadcastRange}</p>
        <div class="broadcast-filters">
          <div class="broadcast-bands" role="group" aria-label="放送種別">
            ${['すべて', 'BS', 'CS'].map((band, index) => `<button type="button" aria-pressed="${index === 0}" aria-label="${band} 0件">${band}<span aria-hidden="true">0</span></button>`).join('')}
          </div>
          <select aria-label="音声の種類">
            ${['字幕・吹替すべて', '字幕', '吹替', '原語', '未確認'].map(label => `<option>${label}</option>`).join('')}
          </select>
        </div>
        <p class="schedule-empty">今後30日間の放送予定は登録されていません。</p>
        <a class="section-link" ${pageLink(`${currentAppPath}#watch-options`)}>${icon('plus')}放送予定を登録</a>
      </section>
    </div>
  </section>`;
}

function record() {
  return `<aside class="content-section record" id="my-record" aria-labelledby="record-title">
    <h2 id="record-title">評価・メモ</h2>
    <section class="public-score">
      <div><h3>世間の評価</h3><p>IMDb · ${detail.votes}票</p></div>
      <p class="score"><strong>${detail.score}</strong><small> / 10</small></p>
    </section>
    <section class="rating-section">
      <h3>${icon('star')}マイ評価</h3>
      <div class="ratings" role="group" aria-label="マイ評価 1〜10">
        ${Array.from({length: 10}, (_, index) => `<button type="button" aria-pressed="false" data-rating="${index + 1}" aria-label="スコア ${index + 1}">${index + 1}</button>`).join('')}
      </div>
      <p class="muted">同じ点数をもう一度押すと評価を解除できます。</p>
    </section>
    <form class="memo-form">
      <label for="memo">${icon('edit')}メモ</label>
      <textarea id="memo" maxlength="500" placeholder="作品についてのメモを書く" aria-describedby="memo-help"></textarea>
      <div class="memo-footer"><output for="memo" data-memo-length>0 / 500</output><button class="button quiet" type="submit" disabled>保存する</button></div>
      <p id="memo-help" class="muted">メモを保存すると所有済みになります。</p>
      <p class="memo-notice" data-memo-notice role="status"></p>
    </form>
  </aside>`;
}

function credits(type, label, entries) {
  const sectionId = `movie-${type}`;
  const listId = `${sectionId}-list`;
  return `<section class="content-section credits" id="${sectionId}">
    <div class="section-heading"><h2>${label} <small>${entries.length}人</small></h2>${scrollerButtons(listId)}</div>
    <ul class="people-list scroller" id="${listId}">
      ${entries.map(([id, name, role, , asset]) => `<li>${personCard({ id, name, role, asset })}</li>`).join('')}
    </ul>
  </section>`;
}

function detailContent(showOverview = true) {
  return `<div class="detail-content">
    <div class="detail-main-column">
      ${showOverview ? overview() : ''}
      ${watchOptions()}
      ${credits('cast', 'キャスト', detail.cast)}
      ${credits('staff', 'スタッフ', detail.staff)}
    </div>
    ${isCinemaDetail ? `<div class="detail-sidebar">
      ${record()}
      ${document.querySelector('#movie-detail-external-links').innerHTML}
    </div>` : record()}
  </div>`;
}

function theaterDetail() {
  return `<main id="main" class="page-width detail-theater">
    ${breadcrumbs()}
    <div class="theater-feature">
      ${stillGallery()}
      <div class="theater-feature-copy">
        ${image(featured.asset, 'detail-poster', true)}
        <div>${detailTitle()}${metadata()}${actions()}</div>
      </div>
      ${isCinemaDetail ? document.querySelector('#movie-detail-edit-action').innerHTML : ''}
    </div>
    ${detailNav()}${detailContent()}
  </main>`;
}

function archiveDetail() {
  return `<main id="main" class="page-width detail-archive">
    ${breadcrumbs()}
    ${detailTitle()}
    <div class="archive-feature">
      ${image(featured.asset, 'detail-poster', true)}
      <div class="archive-facts">${metadata()}${actions()}</div>
      ${stillGallery(1)}
    </div>
    ${detailNav()}${detailContent()}
  </main>`;
}

function programDetail() {
  return `<main id="main" class="page-width detail-program">
    ${breadcrumbs()}
    <div class="program-feature">
      ${image(featured.asset, 'detail-poster', true)}
      <div class="program-copy">${detailTitle()}${metadata()}${overview()}${actions()}</div>
    </div>
    ${detailNav()}
    <div class="program-still">${stillGallery(2)}</div>
    ${detailContent(false)}
  </main>`;
}

const layouts = {
  theater: { top: theaterTop, detail: theaterDetail },
  archive: { top: archiveTop, detail: archiveDetail },
  program: { top: programTop, detail: programDetail },
};

const accountDialog = `<dialog id="account-dialog"><form method="dialog">
  <h2>アカウント</h2><p>ログアウトは元の Movie Registry で操作できます。</p>
  <div class="dialog-actions"><a class="button quiet" href="${appUrl(currentAppPath ?? '/top')}" ${appAttributes}>元の画面を開く</a><button class="button primary">閉じる</button></div>
</form></dialog>`;

if (adoptedPage) {
  const site = document.querySelector('.site');
  site.querySelector('[data-site-header]').outerHTML = document.body.dataset.layout === 'auth'
    ? `<header class="site-header"><div class="site-header-inner auth-header">${brand()}<a class="section-link" href="index.html">デザイン一覧</a></div></header>`
    : header();
  site.querySelector('[data-site-footer]').outerHTML = footer();
  const pageSlot = site.querySelector('[data-page-slot]');
  if (pageSlot) pageSlot.outerHTML = layouts.theater[page]();
  site.insertAdjacentHTML('afterend', accountDialog);
  const anchor = document.getElementById(location.hash.slice(1));
  if (anchor) requestAnimationFrame(() => anchor.scrollIntoView());
} else {
  document.title = `${isDetail ? featured.title : 'トップ'} · ${designs[design].name} | Movie Registry`;
  document.querySelector('#comparison').innerHTML = comparisonBar();
  document.querySelector('#preview').innerHTML = `<div class="site design-${design}">
    ${header()}<div class="site-content">${layouts[design][page]()}${footer()}</div>
  </div>${accountDialog}`;
}

const mobileMenu = document.querySelector('.mobile-menu-button');
mobileMenu?.addEventListener('click', () => {
  const open = mobileMenu.getAttribute('aria-expanded') === 'true';
  mobileMenu.setAttribute('aria-expanded', String(!open));
});
document.querySelector('[data-dialog="account"]')?.addEventListener('click', () => {
  document.querySelector('.account').open = false;
  document.querySelector('#account-dialog').showModal();
});

const motion = matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth';
document.querySelectorAll('.scroller-buttons').forEach(group => {
  const [previous, next] = group.querySelectorAll('button');
  const list = document.getElementById(previous.getAttribute('aria-controls'));
  const update = () => {
    previous.disabled = list.scrollLeft < 2;
    next.disabled = list.scrollLeft >= list.scrollWidth - list.clientWidth - 2;
  };
  for (const button of [previous, next]) {
    button.addEventListener('click', () => list.scrollBy({
      left: Number(button.dataset.scroll) * list.clientWidth * .8,
      behavior: motion,
    }));
  }
  list.addEventListener('scroll', update, { passive: true });
  new ResizeObserver(update).observe(list);
  update();
});

if (isDetail) {
  const gallery = document.querySelector('[data-gallery]');
  gallery.querySelectorAll('[data-gallery-step]').forEach(button => {
    button.addEventListener('click', () => {
      const count = detail.images.length;
      const index = (Number(gallery.dataset.index) + Number(button.dataset.galleryStep) + count) % count;
      gallery.dataset.index = index;
      const still = gallery.querySelector('.viewing-still');
      still.src = assetUrl(detail.images[index].asset);
      still.alt = `${featured.title}の場面写真 ${index + 1}`;
      gallery.querySelector('[data-gallery-count]').textContent = index + 1;
    });
  });

  const shortcuts = [...document.querySelectorAll('.detail-nav a')];
  function selectShortcut(hash) {
    const active = shortcuts.find(link => link.hash === hash) ?? shortcuts[0];
    shortcuts.forEach(link => {
      link.classList.toggle('active', link === active);
      if (link === active) link.setAttribute('aria-current', 'location');
      else link.removeAttribute('aria-current');
    });
  }
  shortcuts.forEach(link => link.addEventListener('click', () => selectShortcut(link.hash)));
  window.addEventListener('hashchange', () => selectShortcut(location.hash));
  selectShortcut(location.hash);

  const wishlist = document.querySelector('[data-state="wishlist"]');
  const owned = document.querySelector('[data-state="owned"]');
  const memo = document.querySelector('#memo');
  const memoForm = document.querySelector('.memo-form');
  const memoSave = memoForm.querySelector('button');
  const memoLength = memoForm.querySelector('[data-memo-length]');
  const memoNotice = memoForm.querySelector('[data-memo-notice]');
  const setPressed = (button, active, label) => {
    button.setAttribute('aria-pressed', String(active));
    button.querySelector('span').textContent = label;
  };
  let savedMemo = '';

  wishlist.addEventListener('click', () => {
    const active = wishlist.getAttribute('aria-pressed') === 'false';
    setPressed(wishlist, active, active ? 'ほしい登録済み' : 'ほしい');
  });
  owned.addEventListener('click', () => {
    const active = owned.getAttribute('aria-pressed') === 'false';
    setPressed(owned, active, active ? '所有済み' : '未所有');
    if (!active) {
      savedMemo = '';
      memo.value = '';
      memo.dispatchEvent(new Event('input'));
    }
  });
  const ratings = [...document.querySelectorAll('[data-rating]')];
  ratings.forEach(button => button.addEventListener('click', () => {
    const active = button.getAttribute('aria-pressed') === 'false';
    ratings.forEach(rating => rating.setAttribute('aria-pressed', String(active && rating === button)));
  }));
  memo.addEventListener('input', () => {
    memoLength.textContent = `${memo.value.length} / 500`;
    memoSave.disabled = memo.value === savedMemo;
    memoNotice.textContent = '';
  });
  memoForm.addEventListener('submit', event => {
    event.preventDefault();
    savedMemo = memo.value;
    setPressed(owned, true, '所有済み');
    memoSave.disabled = true;
    memoNotice.textContent = 'プレビュー内でメモを保存しました。';
  });

  const bands = [...document.querySelectorAll('.broadcast-bands button')];
  bands.forEach(button => button.addEventListener('click', () => {
    bands.forEach(band => band.setAttribute('aria-pressed', String(band === button)));
  }));
}
