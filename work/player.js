(() => {
  const watchedSignal = 'so-xem-phim:watched-threshold';
  const keySignal = 'so-xem-phim:fullscreen-key';
  const pauseSignal = 'so-xem-phim:pause';
  const reported = new WeakSet();
  const restored = new WeakSet();
  const resumeMessage = 'so-xem-phim:resume';
  const resumeKey = 'so-xem-phim:position:' + location.pathname;
  let resumePosition = null;
  let lastSaved = 0;

  function handleResume(message) {
    if (window !== top) {
      parent.postMessage(message, '*');
      return;
    }
    try {
      if (message.action === 'request') {
        const seconds = Number(localStorage.getItem(resumeKey));
        distributePosition(seconds);
      } else if (message.action === 'save') {
        if (Number.isFinite(message.seconds) && message.seconds > 0)
          localStorage.setItem(resumeKey, String(message.seconds));
      } else if (message.action === 'clear') {
        localStorage.setItem(resumeKey, '0');
      }
    } catch (_) {}
  }

  function restoreVideo(video) {
    if (!(video instanceof HTMLVideoElement) || restored.has(video) ||
        resumePosition === null || !Number.isFinite(video.duration) || video.duration < 60) return;
    restored.add(video);
    if (resumePosition > 0 && resumePosition < video.duration - 1 && video.currentTime < 2)
      video.currentTime = resumePosition;
  }

  function distributePosition(seconds) {
    resumePosition = seconds;
    document.querySelectorAll('video').forEach(restoreVideo);
    document.querySelectorAll('iframe').forEach(frame => frame.contentWindow?.postMessage(
      {type:resumeMessage,action:'restore',seconds}, '*'));
  }

  document.addEventListener('loadedmetadata', event => {
    if (!(event.target instanceof HTMLVideoElement) || event.target.duration < 60) return;
    if (resumePosition === null) handleResume({type:resumeMessage,action:'request'});
    else restoreVideo(event.target);
  }, true);

  function relay(message) {
    if (window !== top) parent.postMessage(message, '*');
    else if (message === watchedSignal)
      chrome.webview.postMessage({kind:'watched-threshold',url:location.href,title:document.title});
    else if (message?.type === keySignal)
      chrome.webview.postMessage({kind:message.key === 'F11' ? 'fullscreen-toggle' : 'fullscreen-exit'});
  }

  document.addEventListener('keydown', event => {
    if (event.key !== 'F11' && event.key !== 'Escape') return;
    if (event.key === 'F11') event.preventDefault();
    relay({type:keySignal,key:event.key});
  }, true);

  function checkProgress(event) {
    const video = event.target;
    if (!(video instanceof HTMLVideoElement) || reported.has(video)) return;
    if (!Number.isFinite(video.duration) || video.duration < 60) return;
    const ranges = video.played;
    let watchedSeconds = 0;
    for (let index = 0; index < ranges.length; index++)
      watchedSeconds += ranges.end(index) - ranges.start(index);
    if (watchedSeconds * 3 < video.duration * 2) {
      if (restored.has(video) && !video.seeking && (event.type === "pause" || Date.now() - lastSaved >= 1000)) {
        lastSaved = Date.now();
        handleResume({type:resumeMessage,action:"save",seconds:video.currentTime});
      }
      return;
    }
    handleResume({type:resumeMessage,action:"clear"});

    reported.add(video);
    relay(watchedSignal);
  }
  document.addEventListener('timeupdate', checkProgress, true);
  document.addEventListener('ended', checkProgress, true);
  document.addEventListener('pause', checkProgress, true);
  document.addEventListener('emptied', event => {
    if (event.target instanceof HTMLVideoElement) reported.delete(event.target);
  }, true);

  window.addEventListener('message', event => {
    if (window !== top && event.source === parent && event.data === pauseSignal) {
      document.querySelectorAll('video').forEach(video => video.pause());
      document.querySelectorAll('iframe').forEach(frame => frame.contentWindow?.postMessage(pauseSignal, '*'));
      return;
    }
    if (window !== top && event.source === parent && event.data?.type === resumeMessage && event.data.action === "restore") {
      distributePosition(event.data.seconds);
      return;
    }
    if (event.data !== watchedSignal && event.data?.type !== keySignal && event.data?.type !== resumeMessage) return;
    if (!Array.from(document.querySelectorAll('iframe')).some(frame => frame.contentWindow === event.source)) return;
    if (event.data?.type === resumeMessage) handleResume(event.data);
    else relay(event.data);
  });
})();

