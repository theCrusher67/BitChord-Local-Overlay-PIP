'use strict';

const suffixes=['googleusercontent.com','ytimg.com','ggpht.com','mzstatic.com','scdn.co','spotifycdn.com'];
function clean(v,max){return typeof v==='string'?v.slice(0,max):'';}
function number(v){return typeof v==='number'&&Number.isFinite(v)&&v>=0?v:null;}
function cleanLyrics(value){
  if(!Array.isArray(value))return null;
  const lines=[];let budget=0;
  for(const line of value.slice(0,500)){
    const time=number(line?.time),end=number(line?.end),text=clean(line?.text,400);
    if(time===null||time>9999999)continue;
    budget+=text.length;if(budget>60000)break;
    lines.push({time,end:end!==null&&end>=time&&end<=9999999?end:null,text});
  }
  return lines.length?lines:null;
}
function validArtwork(value){
  if(typeof value!=='string'||value.length>800000)return '';
  if(/^data:image\/(png|jpeg|webp|gif);base64,[A-Za-z0-9+/=]+$/i.test(value))return value;
  try{const u=new URL(value);if(u.protocol==='https:'&&suffixes.some(s=>u.hostname===s||u.hostname.endsWith('.'+s)))return u.href;}catch(_){}
  return '';
}
async function getArtwork(url){
  if(!url)return '';
  try{
    const r=await fetch(url,{credentials:'omit',redirect:'error',signal:AbortSignal.timeout(5000)});
    if(!r.ok||!/^image\/(png|jpe?g|webp|gif)(;|$)/i.test(r.headers.get('content-type')||''))return '';
    const size=Number(r.headers.get('content-length'));if(size>512000)return '';
    const blob=await r.blob();if(blob.size>512000)return '';
    let arr;
    try {
      const bitmap=await createImageBitmap(blob);const canvas=new OffscreenCanvas(128,128);const ctx=canvas.getContext('2d');
      const normalized=Math.max(128/bitmap.width,128/bitmap.height),width=bitmap.width*normalized,height=bitmap.height*normalized;
      ctx.drawImage(bitmap,(128-width)/2,(128-height)/2,width,height);bitmap.close();arr=new Uint8Array(await (await canvas.convertToBlob({type:'image/png'})).arrayBuffer());
    } catch (_) { if(!/^image\/(png|jpe?g|gif)(;|$)/i.test(blob.type))return '';arr=new Uint8Array(await blob.arrayBuffer()); }
    if(arr.byteLength>512000)return '';
    let bin='';for(let i=0;i<arr.length;i+=8192)bin+=String.fromCharCode(...arr.subarray(i,i+8192));return btoa(bin);
  }catch(_){return '';}
}

importScripts('config.js');
if(!Number.isInteger(PORT)||PORT<1024||PORT>65535)throw new Error('Run Install Helper.cmd to configure the local port.');
const ENDPOINT='http://127.0.0.1:'+PORT+'/bit-chord-overlay';
async function request(msg){
  const r=await fetch(ENDPOINT,{method:'POST',headers:{'Content-Type':'application/json','X-BitChord-Key':KEY},body:JSON.stringify(msg),credentials:'omit',cache:'no-store',redirect:'error',signal:AbortSignal.timeout(4500)});
  if(!r.ok)throw new Error('Local helper returned HTTP '+r.status+'.');
  return r.json();
}
chrome.runtime.onConnect.addListener(page=>{
  if(page.name!=='bit-chord-native-v2'||!page.sender?.url||!page.sender.url.startsWith('https://bitchord-8bw.pages.dev/')){page.disconnect();return;}
  const session=Array.from(crypto.getRandomValues(new Uint8Array(16)),b=>b.toString(16).padStart(2,'0')).join('');
  let closed=false,opening=false,active=false,busy=false,pendingState=null,pendingArt=null,artKey='',generation=0,poll=null,failures=0,lyricsAck='';
  function tell(kind,extra={}){if(!closed){try{page.postMessage({kind,...extra});}catch(_){}}}
  function stop(){active=false;if(poll!==null)clearInterval(poll);poll=null;generation++;}
  function closeRemote(){request({kind:'close',session}).catch(()=>{});}
  async function pump(){
    if(busy||!active||closed)return;
    busy=true;
    try{
      const msg=pendingState||pendingArt||{kind:'poll'};
      if(pendingState)pendingState=null;else if(pendingArt)pendingArt=null;
      const wire={...msg,session};delete wire.lyricsKey;
      if(msg.lyricsKey===lyricsAck)delete wire.lyrics;
      const result=await request(wire);
      if(closed)return;
      failures=0;
      if(result.kind==='closed'){stop();tell('closed');return;}
      if(result.kind!=='ok')throw new Error('Local helper rejected the update.');
      if(msg.kind==='state')lyricsAck=msg.lyricsKey||'';
      for(const m of result.commands||[])if(m.kind==='command'&&['play','pause','nexttrack','previoustrack','seekto','lyricsmode'].includes(m.action))tell('command',{action:m.action,seekTime:number(m.seekTime),enabled:m.enabled===true});
    }catch(e){if(!closed&&++failures>=3){stop();tell('error',{message:'Connection to the local helper was lost. Double-click Start Helper.cmd and try again.'});}}
    finally{busy=false;if(active&&!closed&&(pendingState||pendingArt))pump();}
  }
  page.onMessage.addListener(async msg=>{
    if(msg.kind==='open'&&!active&&!opening){
      opening=true;
      try{
        const r=await request({kind:'open',session});
        if(closed){closeRemote();return;}
        if(r.kind!=='ready')throw new Error(r.message||'Helper could not open player.');
        active=true;tell('ready');poll=setInterval(pump,800);pump();
      }catch(e){if(!closed)tell('error',{message:'Cannot connect to the local helper. Run Install Helper.cmd once, or Start Helper.cmd if already installed. '+e.message});}
      finally{opening=false;}
    }else if(msg.kind==='state'&&(active||opening)){
      const s=msg.state||{};const artwork=validArtwork(s.artwork);const state={kind:'state',title:clean(s.title,300),artist:clean(s.artist,300),lyric:clean(s.lyric,400),elapsed:number(s.elapsed),duration:number(s.duration),playing:s.playing===true,rate:typeof s.rate==='number'&&Number.isFinite(s.rate)&&s.rate>0&&s.rate<=4?s.rate:1};
      if(Number.isSafeInteger(s.lyricsRevision)&&s.lyricsRevision>0){
        state.lyricsKey=JSON.stringify([state.title,state.artist,s.lyricsRevision]);
        if(state.lyricsKey!==lyricsAck){const lines=cleanLyrics(s.lyrics);if(lines)state.lyrics=lines;else delete state.lyricsKey;}
      }
      if(artwork!==artKey){artKey=artwork;const serial=++generation;pendingArt=null;state.clearArt=true;getArtwork(artwork).then(data=>{if(data&&serial===generation&&!closed&&(active||opening)){pendingArt={kind:'art',data};pump();}});}
      if(pendingState?.clearArt)state.clearArt=true;
      pendingState=state;pump();
    }
  });
  page.onDisconnect.addListener(()=>{closed=true;stop();if(!opening)closeRemote();});
});
