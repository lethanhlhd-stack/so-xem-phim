let queue = Promise.resolve();
function schedule(task) { queue = queue.then(task).catch(() => {}); }
async function sendPending() {
  const {pending = []} = await chrome.storage.local.get('pending');
  while (pending.length) {
    const entry = pending[0];
    const address = new URL('http://127.0.0.1:47362/watched');
    address.search = new URLSearchParams({key:'934ab6bf7858424ea402dbfb0dc5e7179',url:entry.url,title:entry.title});
    const reply = await fetch(address, {signal: AbortSignal.timeout(3000)});
    if (!reply.ok) return;
    pending.shift();
    await chrome.storage.local.set({pending});
  }
}
chrome.runtime.onMessage.addListener((message, sender) => {
  if (!sender.url || !/^https:\/\/(www\.)?yanhh3d\.ee\//i.test(sender.url)) return;
  if (/^(thu-[2-7]|chu-nhat)$/.test(message.day || '')) {
    const address = new URL('http://127.0.0.1:47362/day');
    address.search = new URLSearchParams({key:'934ab6bf7858424ea402dbfb0dc5e7179',day:message.day});
    fetch(address,{signal:AbortSignal.timeout(3000)}).catch(() => {});
    return;
  }
  schedule(async () => {
    const {pending = []} = await chrome.storage.local.get('pending');
    if (!pending.some(entry => entry.url === message.url)) pending.push(message);
    await chrome.storage.local.set({pending});
    await sendPending();
  });
});
chrome.alarms.create('retry', {periodInMinutes: 1});
chrome.alarms.onAlarm.addListener(alarm => { if (alarm.name === 'retry') schedule(sendPending); });
chrome.runtime.onStartup.addListener(() => schedule(sendPending));

