(() => {
  'use strict';
  if (window.top !== window || window.__bcNativeOverlayV2) return;
  // No extension APIs, storage, or remote services are used by this script.
  // Observe the site's standard media-session information and transport actions.
  const actions = new Map();
  const mediaElements = new Set();
  const trackedMedia = new WeakSet();
  const mediaEvents = ['timeupdate','play','pause','seeking','seeked','ratechange','loadedmetadata','ended'];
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
      // Some players use new Audio() without attaching it to the document.
      if(!trackedMedia.has(m)){
        trackedMedia.add(m);
        for(const event of mediaEvents)m.addEventListener(event,ev=>{if(!m.isConnected)mediaUpdate(ev);});
      }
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
        if((open||pending)&&performance.now()-lastPush>=300)queueMicrotask(pushState);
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
  // BEGIN app lyrics reader
  // BitChord's web player uses am-lyrics. Read only already-loaded lyric data
  // or an explicitly marked current line inside its open shadow DOM.
  // No added network requests, account credentials, provider access or disk cache.
  const lyricSelector = '[data-lyric-line],[data-line-index],[data-testid="current-lyric"],[part~="line"],[part~="lyric-line"],.lyric-line,.lyrics-line,.lyricLine,.line,.line-container,.lyrics-row,.lyric-row,.lyric,.lyrics-item,.line-wrapper,.active-line,.current-line,.selected-line,.line-active,.active-lyric,.currentLine,.activeLine';
  const currentMarker = '[aria-current="true"],[aria-current="time"],[aria-selected="true"],[data-active="true"],[data-current="true"],[data-state="active"],[data-highlighted="true"],[data-testid="current-lyric"],[part~="active"],[part~="current"],.active,.current,.selected,.highlighted,.is-active,.is-current,.playing,.active-line,.current-line,.selected-line,.line-active,.active-lyric,.currentLine,.activeLine';
  const panelSelector = '[data-testid="lyrics"],[data-testid="lyrics-panel"],[aria-label="Lyrics" i],[data-lyrics-container],.lyrics-container';
  const componentHistory = new WeakMap();
  // In-memory, current-song only. Native Windows clock uses these timestamps.
  let lyricTrack = '', timedLyrics = null, lyricRevision = 0;
  function lyricText(s) {
    if (typeof s !== 'string') return '';
    const value = s.replace(/\s+/g, ' ').trim();
    return value.length <= 400 ? value : '';
  }
  function lyricIdentity(s) {
    return typeof s === 'string' ? s.normalize('NFKC').toLocaleLowerCase().replace(/[\s\p{P}]+/gu, ' ').trim() : '';
  }
  function componentTrackMatches(el, title, artist) {
    const ownTitle = lyricIdentity(el.songTitle || el.getAttribute('song-title'));
    const ownArtist = lyricIdentity(el.songArtist || el.getAttribute('song-artist'));
    const t = lyricIdentity(title), a = lyricIdentity(artist);
    if (!t || t === 'waiting for music') return false;
    if (ownTitle && ownTitle !== t) return false;
    // One source may only name the first artist in a collaboration.
    if (ownArtist && a && ownArtist !== a && !(' '+a+' ').includes(' '+ownArtist+' ') && !(' '+ownArtist+' ').includes(' '+a+' ')) return false;
    return true;
  }
  // Read the component's documented TTML property without initiating a lyric lookup.
  function ttmlSeconds(value) {
    if (typeof value !== 'string') return NaN;
    const v = value.trim();
    let m = /^([\d.]+)(ms|s|m|h)$/.exec(v);
    if (m) { const n = Number(m[1]); return Number.isFinite(n) ? n * ({ms:.001,s:1,m:60,h:3600}[m[2]]) : NaN; }
    if (!/^\d+:\d{2}(?::\d{2})?(?:\.\d+)?$/.test(v)) return NaN;
    const parts = v.split(':').map(Number);
    if (parts.slice(1).some(p => p >= 60)) return NaN;
    return parts.reduce((a, n) => a*60+n, 0);
  }
  function parseTtml(xml) {
    if (typeof xml !== 'string' || xml.length > 600000 || !/<(?:\w+:)?tt(?:\s|>)/i.test(xml) || /<!DOCTYPE/i.test(xml)) return [];
    try {
      const doc = new DOMParser().parseFromString(xml, 'application/xml');
      if (doc.getElementsByTagName('parsererror').length) return [];
      const nodes = [...doc.getElementsByTagNameNS('*', 'p')].slice(0, 4000);
      const lines = [];
      for (const node of nodes) {
        const time = ttmlSeconds(node.getAttribute('begin'));
        if (!Number.isFinite(time) || time < 0) continue;
        let end = ttmlSeconds(node.getAttribute('end'));
        const duration = ttmlSeconds(node.getAttribute('dur'));
        if (!Number.isFinite(end) && Number.isFinite(duration)) end = time + duration;
        const text = lyricText(node.textContent);
        lines.push({time, end:Number.isFinite(end)&&end>=time?end:null, text});
      }
      return lines.sort((a,b)=>a.time-b.time);
    } catch (_) { return []; }
  }
  // The app's am-lyrics component may have parsed its provider's response itself,
  // rather than receiving TTML as a property. Read only its in-memory lyric lines.
  function parseComponentLines(raw, duration) {
    if (!Array.isArray(raw) || !raw.length || raw.length > 4000) return [];
    const ms = value => typeof value === 'number' && Number.isFinite(value) ? value / 1000 : typeof value === 'string' && /^\d+(?:\.\d+)?$/.test(value) ? Number(value) / 1000 : NaN;
    const result = [];
    for (const item of raw) {
      if (!item || typeof item !== 'object') continue;
      const syllables=Array.isArray(item.syllables)?item.syllables:Array.isArray(item.words)?item.words:[];
      const first=syllables[0], last=syllables[syllables.length-1];
      const start = ms(item.startTimeMs ?? item.startTime ?? item.start ?? item.begin ?? first?.startTimeMs ?? first?.startTime ?? first?.start);
      const end = ms(item.endTimeMs ?? item.endTime ?? item.end ?? last?.endTimeMs ?? last?.endTime ?? last?.end);
      if (!Number.isFinite(start) || start < 0 || (Number.isFinite(duration) && start > duration + 5)) continue;
      let text = lyricText(item.text ?? item.lyric ?? item.content ?? (typeof item.words === 'string' ? item.words : ''));
      if (!text && syllables.length) {
        const fragments = syllables.slice(0,500).map(word => typeof word?.text === 'string' ? word.text : '');
        text = lyricText(fragments.join(fragments.some(v => /\s/.test(v)) ? '' : ' '));
      }
      if (text) result.push({time:start,end:Number.isFinite(end)&&end>start?end:null,text});
    }
    // Unsynchronized text often has a zero timestamp on every line.
    if (result.length > 1 && result.every(line=>line.time===result[0].time)) return [];
    return result.sort((a,b)=>a.time-b.time);
  }
  function parseRenderedLines(root, duration) {
    if (!root?.querySelectorAll) return [];
    const result=[];
    for (const line of [...root.querySelectorAll('.lyrics-line,.lyric-line,[data-line-index]')].slice(0,500)) {
      const pieces=[...line.querySelectorAll('.lyrics-syllable[data-start-time],[data-start-time][data-end-time]')].slice(0,500);
      const start=Number(line.getAttribute('data-start-time') ?? pieces[0]?.getAttribute('data-start-time'))/1000;
      const end=Number(line.getAttribute('data-end-time') ?? pieces[pieces.length-1]?.getAttribute('data-end-time'))/1000;
      if (!Number.isFinite(start) || start<0 || (Number.isFinite(duration)&&start>duration+5)) continue;
      const main=line.querySelector('[part~="line-text"],[data-lyric-text],.lyric-text,.line-text,.main-line');
      const value=lyricText((main||line).textContent);
      if(value)result.push({time:start,end:Number.isFinite(end)&&end>start?end:null,text:value});
    }
    if(result.length>1&&result.every(line=>line.time===result[0].time))return [];
    return result.sort((a,b)=>a.time-b.time);
  }
  function rememberTimeline(key, lines) {
    const safe=[];let budget=0;
    for(const line of lines.slice(0,500)){
      budget+=line.text.length;if(budget>60000)break;safe.push(line);
    }
    if(!safe.length)return;
    const signature=JSON.stringify(safe);
    if(timedLyrics?.key===key&&timedLyrics.signature===signature)return;
    timedLyrics={key,lines:safe,signature,revision:++lyricRevision};
  }
  function timelineLine(lines, elapsed) {
    if (!lines?.length || !Number.isFinite(elapsed)) return '';
    let lo=0, hi=lines.length-1, found=-1;
    while(lo<=hi){const mid=(lo+hi)>>1;if(lines[mid].time<=elapsed){found=mid;lo=mid+1;}else hi=mid-1;}
    if (found<0) return '♪';
    const line=lines[found];
    if (line.end!==null && elapsed>=line.end) return '♪';
    return line.text || '♪';
  }
  function activeLyricIn(root, strictLine) {
    if (!root?.querySelectorAll) return '';
    // Prioritize a current-line marker over completed or individually highlighted words.
    const preferred = '[aria-current="true"],[aria-current="time"],[data-current="true"],[data-testid="current-lyric"],[part~="current"],.current,.is-current,.current-line,.currentLine';
    for (const selector of [preferred, currentMarker]) {
      const lines = new Set();
      for (const marker of [...root.querySelectorAll(selector)].slice(0, 200)) {
        const line = marker.matches(lyricSelector) ? marker : marker.closest(lyricSelector);
        if (line && root.contains(line)) lines.add(line);
        else if (!strictLine && marker.matches('[aria-current="true"],[aria-current="time"],[data-testid="current-lyric"]')) lines.add(marker);
      }
      // Multiple simultaneously active/ambiguous lines are not treated as a guess.
      if (lines.size !== 1) continue;
      const line = [...lines][0];
      const main = line.querySelector('[part~="line-text"],[data-lyric-text],.lyric-text,.line-text,.main-line');
      const value = lyricText((main || line).textContent);
      if (value) return value;
    }
    return '';
  }
  function currentLyric(title, artist, elapsed, duration) {
    const key = lyricIdentity(title)+'\u0000'+lyricIdentity(artist);
    if (key !== lyricTrack) { lyricTrack=key;timedLyrics=null; }
    if (!title || title==='Waiting for music') return '';
    for (const el of document.querySelectorAll('am-lyrics')) {
      if (!componentTrackMatches(el,title,artist)) continue;
      const xml = typeof el.ttml === 'string' && el.ttml ? el.ttml : el.getAttribute('ttml') || '';
      const raw = Array.isArray(el.lyrics) ? el.lyrics : null;
      const prior = componentHistory.get(el);
      const previousTrack = prior && prior.key !== key;
      // Avoid presenting an old asynchronous lyric payload for a newly started song.
      if (previousTrack && ((xml && prior.xml === xml) || (raw && prior.raw === raw))) continue;
      const root = el.shadowRoot || el;
      const live = activeLyricIn(root,true);
      if (previousTrack && !xml && prior.live && prior.live === live) continue;
      if (!prior || prior.key!==key || prior.xml!==xml || prior.raw!==raw || !prior.lines.length) {
        let lines = parseTtml(xml);
        if (!lines.length) lines=parseComponentLines(raw,duration);
        if (!lines.length) lines=parseRenderedLines(root,duration);
        componentHistory.set(el,{key,xml,raw,live,lines});
      } else prior.live=live;
      const entry = componentHistory.get(el);
      // currentTime on the visual component may stop when the browser is minimized.
      const now = Number.isFinite(elapsed) ? elapsed : Number.isFinite(el.currentTime) ? el.currentTime/1000 : NaN;
      if (entry?.lines?.length) {
        rememberTimeline(key,entry.lines);
        return timelineLine(entry.lines,now);
      }
      if (live) return live;
    }
    // Older or alternative player versions may render line markers outside am-lyrics.
    for (const panel of document.querySelectorAll(panelSelector)) {
      if (panel.querySelector('am-lyrics')) continue;
      const value = activeLyricIn(panel,false);
      if (value) return value;
    }
    // If BitChord supplied timed data, keep following that song after the panel closes.
    return timedLyrics?.key===key ? timelineLine(timedLyrics.lines,elapsed) : '';
  }
  // END app lyrics reader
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
    const lyric=currentLyric(title,artist,elapsed,duration);
    const rate=finite(m?.playbackRate)?m.playbackRate:finite(position?.rate)?position.rate:1;
    return {title,artist,artwork,playing,duration,elapsed,rate,lyric,lyrics:timedLyrics?.lines||null,lyricsRevision:timedLyrics?.revision||0,available: !!metadata?.title || !!fallback.title || !!m};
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
  let launcher, open=false, pending=false, timer=null, lyricsEnabled=false, autoOpenedTrack='', lastPush=0;
  function post(kind,extra={}){window.postMessage({channel,from:'page',kind,...extra},location.origin);}
  function maybeOpenLyrics(s){
    if(!lyricsEnabled||!s.available||s.lyrics||s.lyric||!s.title||s.title==='Waiting for music')return;
    const key=lyricIdentity(s.title)+'\u0000'+lyricIdentity(s.artist);
    if(autoOpenedTrack===key||document.querySelector('am-lyrics'))return;
    if([...document.querySelectorAll(panelSelector)].some(el=>!el.matches('button,[role="button"]')))return;
    const button=labeledButton(/^(lyrics|show lyrics|open lyrics|song lyrics|view lyrics|toggle lyrics)$/i);
    if(!button||button.getAttribute('aria-expanded')==='true'||button.getAttribute('aria-pressed')==='true')return;
    // Use BitChord's own lyrics UI once per track; no new provider or separate request.
    autoOpenedTrack=key;button.click();
  }
  function pushState(){
    if(!open&&!pending)return;
    lastPush=performance.now();const s=readState();maybeOpenLyrics(s);
    post('state',{state:{title:s.title,artist:s.artist,artwork:s.artwork,playing:s.playing,lyric:s.lyric,lyrics:s.lyrics,lyricsRevision:s.lyricsRevision,rate:s.rate,elapsed:finite(s.elapsed)?s.elapsed:null,duration:finite(s.duration)?s.duration:null}});
  }
  // Media events continue during background playback even when visual animations stop.
  function mediaUpdate(ev){if((open||pending)&&ev.target instanceof HTMLMediaElement&& (ev.type!=='timeupdate'||performance.now()-lastPush>=300))pushState();}
  for(const type of mediaEvents)document.addEventListener(type,mediaUpdate,true);
  document.addEventListener('visibilitychange',()=>pushState());
  function label(){if(launcher){launcher.textContent=pending?'Opening…':open?'Close mini player':'Mini player';launcher.setAttribute('aria-pressed',String(open));}}
  function stop(){open=false;pending=false;lyricsEnabled=false;autoOpenedTrack='';if(timer!==null){clearInterval(timer);timer=null;}label();}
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
      if(msg.action==='lyricsmode'){lyricsEnabled=msg.enabled===true;if(lyricsEnabled)autoOpenedTrack='';pushState();return;}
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



