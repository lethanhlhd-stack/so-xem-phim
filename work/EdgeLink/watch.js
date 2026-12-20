document.addEventListener('ended', event => {
  const video = event.target;
  if (!(video instanceof HTMLVideoElement) || video.duration < 60 || !Number.isFinite(video.duration)) return;
  chrome.runtime.sendMessage({url: location.href, title: document.title}).catch(() => {});
}, true);

document.addEventListener('click', event => {
  if (!(event.target instanceof Element)) return;
  const tab = event.target.closest('.table_schedule-date .lichchieu[data-id], .day-tabs .day-tab[data-id]');
  if (!tab) return;
  chrome.runtime.sendMessage({day: tab.dataset.id}).catch(() => {});
}, true);
