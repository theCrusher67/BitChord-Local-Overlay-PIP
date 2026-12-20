(() => {
  'use strict';
  const channel='bit-chord-native-overlay-v2';let port=null,activationAt=-Infinity;
  const send=(kind,extra={})=>window.postMessage({channel,from:'bridge',kind,...extra},location.origin);
  function disconnect(){if(port){const old=port;port=null;try{old.disconnect();}catch(_){}}}
  // Only a real user click on this extension's launcher or its shortcut may start the native app.
  document.addEventListener('click',ev=>{if(ev.isTrusted&&ev.composedPath().some(el=>el?.localName==='bit-chord-native-launcher'))activationAt=performance.now();},true);
  document.addEventListener('keydown',ev=>{if(ev.isTrusted&&ev.altKey&&ev.shiftKey&&ev.code==='KeyP'&&!ev.repeat&&!ev.ctrlKey&&!ev.metaKey)activationAt=performance.now();},true);
  window.addEventListener('message',ev=>{
    if(ev.source!==window||ev.origin!==location.origin||ev.data?.channel!==channel||ev.data?.from!=='page')return;
    const msg=ev.data;
    if(msg.kind==='open'){
      if(port)return;
      if(performance.now()-activationAt>1500){send('error',{message:'Click the Mini player button directly to open the native window.'});return;}
      activationAt=-Infinity;
      try {
        port=chrome.runtime.connect({name:'bit-chord-native-v2'});const current=port;
        port.onMessage.addListener(m=>{if(port!==current)return;if(['ready','closed','error','command'].includes(m.kind))send(m.kind,m);if(m.kind==='closed'||m.kind==='error')disconnect();});
        port.onDisconnect.addListener(()=>{if(port!==current)return;const err=chrome.runtime.lastError;port=null;send(err?'error':'closed',err?{message:err.message}:{});});
        port.postMessage({kind:'open'});
      } catch(e){disconnect();send('error',{message:e.message});}
    } else if(msg.kind==='close'){disconnect();send('closed');}
    else if(msg.kind==='state'&&port){try{port.postMessage({kind:'state',state:msg.state});}catch(_){disconnect();send('closed');}}
  });
})();
