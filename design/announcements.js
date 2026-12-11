const announcementFilters = document.querySelector('#announcement-filters');
const announcementButtons = [...announcementFilters.querySelectorAll('button')];
const announcementEntries = [...document.querySelectorAll('#announcement-list details')];
const announcementCount = document.querySelector('#announcement-count');

function showAnnouncementCategory(category) {
  for (const button of announcementButtons) {
    button.setAttribute('aria-pressed', String(button.value === category));
  }
  for (const entry of announcementEntries) {
    entry.hidden = category !== 'all' && !entry.dataset.category.split(' ').includes(category);
  }
  announcementCount.textContent = `${announcementEntries.filter(entry => !entry.hidden).length}件`;
}

announcementFilters.addEventListener('click', event => {
  const button = event.target.closest('button');
  if (button) showAnnouncementCategory(button.value);
});

function openAnnouncementFromHash(hash) {
  const entry = announcementEntries.find(item => `#${item.id}` === hash);
  if (!entry) return;

  if (entry.hidden) showAnnouncementCategory('all');
  entry.open = true;
  entry.querySelector('summary').focus({ preventScroll: true });
  entry.scrollIntoView({ block: 'start' });
}

document.querySelector('[data-featured-link]').addEventListener('click', event => {
  openAnnouncementFromHash(event.currentTarget.hash);
});
window.addEventListener('hashchange', () => openAnnouncementFromHash(location.hash));
openAnnouncementFromHash(location.hash);
