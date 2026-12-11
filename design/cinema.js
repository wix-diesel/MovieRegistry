document.querySelectorAll('[data-icon]').forEach(element => {
  element.innerHTML = icon(element.dataset.icon);
});

document.querySelectorAll('[data-choice]').forEach(group => {
  group.addEventListener('click', event => {
    const selected = event.target.closest('button[aria-pressed]');
    if (!selected) return;

    const buttons = [...group.querySelectorAll('button[aria-pressed]')];
    for (const button of buttons) {
      const active = button === selected;
      button.setAttribute('aria-pressed', String(active));
      const panel = document.getElementById(button.getAttribute('aria-controls'));
      if (panel) panel.hidden = !active;
    }
    group.dispatchEvent(new Event('change', { bubbles: true }));
  });
});

const catalogCollator = new Intl.Collator('ja', { numeric: true });

document.querySelectorAll('[data-catalog]').forEach(section => {
  const grid = section.querySelector('[data-items]');
  const cards = [...grid.children];
  const search = section.querySelector('[name="q"]');
  const sort = section.querySelector('[name="sort"]');
  const direction = section.querySelector('[data-direction]');
  const count = section.querySelector('[data-count]');
  const empty = section.querySelector('[data-empty]');
  const form = section.querySelector('form');
  const initialQuery = new URLSearchParams(location.search).get('q');
  if (initialQuery) search.value = initialQuery;

  function renderCatalog() {
    const keyword = search.value.trim().toLocaleLowerCase('ja');
    const key = sort.value;
    const multiplier = direction.querySelector('[aria-pressed="true"]').value === 'asc' ? 1 : -1;
    const sorted = [...cards].sort((a, b) => {
      return multiplier * catalogCollator.compare(a.dataset[key] ?? '', b.dataset[key] ?? '');
    });
    let shown = 0;
    for (const card of sorted) {
      card.hidden = !card.dataset.search.toLocaleLowerCase('ja').includes(keyword);
      if (!card.hidden) shown += 1;
    }
    grid.append(...sorted);
    count.textContent = `${shown}件`;
    empty.hidden = shown > 0;
  }

  form.addEventListener('submit', event => {
    event.preventDefault();
    renderCatalog();
  });
  form.addEventListener('input', event => {
    if (event.target === search) renderCatalog();
  });
  form.addEventListener('change', event => {
    if (event.target !== search) renderCatalog();
  });
  renderCatalog();
});

document.querySelectorAll('[data-series-sort]').forEach(sort => {
  const grid = document.getElementById(sort.getAttribute('aria-controls'));
  const cards = [...grid.children];
  sort.addEventListener('change', () => {
    const key = sort.value;
    const sorted = [...cards].sort((a, b) => catalogCollator.compare(a.dataset[key], b.dataset[key]));
    grid.append(...sorted);
  });
});

function showPreviewFeedback(element, message) {
  const container = element.closest('[data-feedback-scope]') ?? document.querySelector('#main');
  const feedback = container.querySelector('.preview-status');
  if (feedback) feedback.textContent = message;
}

document.querySelectorAll('form[data-preview]').forEach(form => {
  form.addEventListener('submit', event => {
    event.preventDefault();
    const target = document.getElementById(form.dataset.reveal ?? '');
    if (target) {
      target.hidden = false;
      target.scrollIntoView({ block: 'nearest' });
    }
    showPreviewFeedback(form, form.dataset.preview || 'プレビュー内で操作を確認しました。');
  });
});

document.querySelectorAll('button[data-feedback]').forEach(button => {
  button.addEventListener('click', () => showPreviewFeedback(button, button.dataset.feedback));
});

document.querySelectorAll('[data-open-dialog]').forEach(button => {
  button.addEventListener('click', () => document.getElementById(button.dataset.openDialog).showModal());
});
