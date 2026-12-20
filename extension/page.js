(() => {
  'use strict';
  if (window.top !== window || window.__bcNativeOverlayV2) return;
  // No extension APIs, storage, or remote services are used by this script.
  // Observe the site's standard media-session information and transport actions.
  const actions = new Map();
  const mediaElements = new Set();
  const session = navigator.mediaSession;
  let position = null, lastTrack = '', pip = null, interval = null, preferredMedia = null;
  let lastPlayback = 'none';
  window.__bcNativeOverlayV2 = true;

  const finite = n => typeof n === 'number' && Number.isFinite(n);
  const clamp = (n, lo, hi) => Math.max(lo, Math.min(hi, n));
  function clock(n) {
    if (!finite(n) || n < 0) return '–:–';
    const s = Math.floor(n), h = Math.floor(s / 3600);
    return (h ? h + ':' : '') + (h ? String(Math.floor(s / 60) % 60).padStart(2, '0') : Math.floor(s / 60)) + ':' + String(s % 60).padStart(2, '0');
  }
  function observeMedia(m) {
    if (m instanceof HTMLMediaElement) {
      mediaElements.add(m);
      if (!m.muted && m.volume > 0) preferredMedia = m;
      if (mediaElements.size > 24) {
        for (const old of mediaElements) {
          if (old !== m && old !== preferredMedia && (old.ended || (old.paused && !old.isConnected))) mediaElements.delete(old);
          if (mediaElements.size <= 16) break;
        }
      }
    }
  }
  try {
    const originalPlay = HTMLMediaElement.prototype.play;
    HTMLMediaElement.prototype.play = function (...args) {
      observeMedia(this);
      return Reflect.apply(originalPlay, this, args);
    };
  } catch (_) {}
  document.addEventListener('play', ev => observeMedia(ev.target), true);
  if (session) {
    try {
      const original = session.setActionHandler.bind(session);
      session.setActionHandler = function (action, handler) {
        const result = original(action, handler);
        if (typeof handler === 'function') actions.set(action, handler);
        else actions.delete(action);
        return result;
      };
    } catch (_) {}
    try {
      const original = session.setPositionState.bind(session);
      session.setPositionState = function (state) {
        const result = original(state);
        if (state && finite(state.duration) && state.duration > 0) {
          const m = session.metadata;
          position = {duration: state.duration, time: finite(state.position) ? state.position : 0,
            rate: finite(state.playbackRate) ? state.playbackRate : 1,
            at: performance.now(), track: (m?.title || '') + '\u0000' + (m?.artist || '')};
        } else position = null;
        return result;
      };
    } catch (_) {}
  }

  function pickMedia() {
    for (const m of document.querySelectorAll('audio,video')) mediaElements.add(m);
    // Ignore muted artwork/canvas videos, and prefer the currently audible element.
    const candidates = [...mediaElements].filter(m => m && !m.muted && m.volume > 0 && finite(m.duration) && m.duration > 0 && !m.ended);
    const playing = candidates.find(m => !m.paused && m.readyState >= 2 && m.tagName === 'AUDIO') || candidates.find(m => !m.paused && m.readyState >= 2);
    if (playing) return playing;
    if (candidates.includes(preferredMedia)) return preferredMedia;
    return candidates.find(m => m.tagName === 'AUDIO') || candidates[0] || null;
  }
  function chooseArtwork(artwork) {
    if (!Array.isArray(artwork)) return '';
    const ordered = [...artwork].filter(x => x && typeof x.src === 'string').sort((a,b) => (parseInt(b.sizes,10)||0) - (parseInt(a.sizes,10)||0));
    for (const item of ordered) {
      try {
        const url = new URL(item.src, location.href);
        if (['https:','http:','blob:','data:'].includes(url.protocol)) return url.href;
      } catch (_) {}
    }
    return '';
  }
  function labeledButton(pattern) {
    return [...document.querySelectorAll('button,[role="button"]')].find(el => {
      if (el.disabled || el.getClientRects().length === 0) return false;
      const labels = [el.getAttribute('aria-label'), el.getAttribute('title'), el.getAttribute('data-tooltip')].filter(Boolean);
      return labels.some(label => pattern.test(label.trim()));
    });
  }
  function fallbackMetadata() {
    // Only use explicit current-track labels, never an arbitrary playlist entry.
    const player = document.querySelector('[aria-label="Now playing" i],[data-testid="now-playing"],[data-testid="player-bar"]');
    const title = player?.querySelector('[data-testid="track-title"],[data-testid="song-title"],[data-track-title]')?.textContent?.trim();
    const artist = player?.querySelector('[data-testid="track-artist"],[data-testid="artist-name"],[data-artist-name]')?.textContent?.trim();
    const art = player?.querySelector('img')?.currentSrc || '';
    return {title: title || '', artist: artist || '', art};
  }
  function readState() {
    const m = pickMedia();
    const metadata = session?.metadata;
    const fallback = !metadata?.title ? fallbackMetadata() : {};
    const title = metadata?.title || fallback.title || 'Waiting for music';
    const artist = metadata?.artist || fallback.artist || (metadata?.title ? '' : 'Start a track in BitChord');
    const artwork = chooseArtwork(metadata?.artwork) || fallback.art || '';
    const track = (metadata?.title || '') + '\u0000' + (metadata?.artist || '');
    const declared = session?.playbackState || 'none';
    const playing = declared === 'playing' || (declared === 'none' && !!m && !m.paused && !m.ended);
    let duration = NaN, elapsed = NaN;
    if (m && finite(m.currentTime) && finite(m.duration)) {
      duration = m.duration; elapsed = m.currentTime;
    } else if (position && (position.track === track || (position.track === '\u0000' && (!lastTrack || lastTrack === '\u0000')))) {
      if (position.track === '\u0000' && track !== '\u0000') position.track = track;
      if (lastPlayback !== declared) {
        if (lastPlayback === 'playing') position.time = clamp(position.time + (performance.now() - position.at) / 1000 * position.rate, 0, position.duration);
        position.at = performance.now();
      }
      duration = position.duration;
      elapsed = clamp(position.time + (playing ? (performance.now() - position.at) / 1000 * position.rate : 0), 0, duration);
    }
    lastTrack = track; lastPlayback = declared;
    return {title,artist,artwork,playing,duration,elapsed,available: !!metadata?.title || !!fallback.title || !!m};
  }
  const actionLabels = {
    play: /^(play|resume)( song| track| music)?$/i,
    pause: /^pause( song| track| music)?$/i,
    nexttrack: /^(next|next track|next song|skip next|skip to next( track| song)?)$/i,
    previoustrack: /^(previous|previous track|previous song|prev|skip previous|skip to previous( track| song)?)$/i
  };
  async function command(action, detail = {}) {
    const handler = actions.get(action);
    if (handler) {
      try { await handler({action, ...detail}); return true; } catch (_) {}
    }
    const button = actionLabels[action] && labeledButton(actionLabels[action]);
    if (button) { button.click(); return true; }
    const m = pickMedia();
    if (m) {
      try {
        if (action === 'play') { await m.play(); return true; }
        if (action === 'pause') { m.pause(); return true; }
        if (action === 'seekto' && finite(detail.seekTime)) { m.currentTime = clamp(detail.seekTime, 0, m.duration); return true; }
      } catch (_) {}
    }
    return false;
  }

  const channel='bit-chord-native-overlay-v2';
  let launcher, open=false, pending=false, timer=null;
  function post(kind,extra={}){window.postMessage({channel,from:'page',kind,...extra},location.origin);}
  function pushState(){const s=readState();post('state',{state:{title:s.title,artist:s.artist,artwork:s.artwork,playing:s.playing,elapsed:finite(s.elapsed)?s.elapsed:null,duration:finite(s.duration)?s.duration:null}});}
  function label(){if(launcher){launcher.textContent=pending?'Opening…':open?'Close mini player':'Mini player';launcher.setAttribute('aria-pressed',String(open));}}
  function stop(){open=false;pending=false;if(timer!==null){clearInterval(timer);timer=null;}label();}
  function toggle(){
    if(open||pending){post('close');stop();return;}
    pending=true;label();post('open');pushState();
    timer=setInterval(pushState,350);
    setTimeout(()=>{if(pending){stop();alert('Overlay helper did not respond. Run Start Helper.cmd and reload BitChord.');}},8000);
  }
  window.addEventListener('message',async ev=>{
    if(ev.source!==window||ev.origin!==location.origin||ev.data?.channel!==channel||ev.data?.from!=='bridge')return;
    const msg=ev.data;
    if(msg.kind==='ready'){open=true;pending=false;label();pushState();}
    else if(msg.kind==='closed'){stop();}
    else if(msg.kind==='error'){stop();alert('Mini player: '+String(msg.message||'Could not connect to the Windows host.').slice(0,250));}
    else if(msg.kind==='command'){
      const allowed=['play','pause','nexttrack','previoustrack','seekto'];
      if(!allowed.includes(msg.action))return;
      const details={};if(msg.action==='seekto'){if(!finite(msg.seekTime)||msg.seekTime<0)return;details.seekTime=msg.seekTime;details.fastSeek=true;}
      await command(msg.action,details);pushState();
    }
  });
  function addLauncher(){
    if(!document.body||document.querySelector('bit-chord-native-launcher'))return;
    const host=document.createElement('bit-chord-native-launcher');host.style.cssText='position:fixed;top:12px;right:14px;z-index:2147483647;pointer-events:auto';
    const root=host.attachShadow({mode:'open'});const css=document.createElement('style');css.textContent=`button{border:1px solid #ffffff28;border-radius:7px;background:#22272de8;color:#f3f1ec;padding:7px 10px;font:600 11px 'Segoe UI',sans-serif;cursor:pointer;box-shadow:0 3px 14px #0005}button:hover{background:#363c40}button:focus-visible{outline:2px solid #88c8b3}`;
    launcher=document.createElement('button');launcher.title='Open frameless Windows player (Alt+Shift+P)';launcher.type='button';launcher.addEventListener('click',ev=>{if(ev.isTrusted)toggle();});root.append(css,launcher);document.body.append(host);label();
  }
  if(document.readyState==='loading')document.addEventListener('DOMContentLoaded',addLauncher,{once:true});else addLauncher();
  document.addEventListener('keydown',ev=>{if(ev.isTrusted&&ev.altKey&&ev.shiftKey&&ev.code==='KeyP'&&!ev.repeat&&!ev.ctrlKey&&!ev.metaKey){ev.preventDefault();toggle();}});
})();



