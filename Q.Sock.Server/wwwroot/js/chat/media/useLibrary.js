import {deviceFetch} from "./deviceFetch.js";
import { api, attach, operationId } from "../chat-api.js";
import { moduleApi } from "../modules/module-contract.js";
import { mergeTracks, searchSource } from "./sources.js";

export function useLibrary(me) {
    const state = Vue.reactive({ entry:null, lists:[], list:"library", q:"", tracks:[], external:[], busy:false,
        blocked:[], providers:[], pending:[], importing:null, error:"", info:"", more:false, current:null, failedTrack:null, loadingAudio:false, playing:false, progress:0, duration:0,
        volume:0.65, shuffle:false, repeat:false, subscriptions:false, queue:[], dialog:"", target:null, sending:false });
    let request, intent=0, revision=0, audioUrl,playRequest;
    const audio = new Audio();
    audio.referrerPolicy='no-referrer';
    audio.volume=state.volume;
    const library = (path="", options) => moduleApi(state.entry.moduleId,state.entry.dataUrl.replace(/\/library$/,"")+path,{},options);
    const extension=type=>({"audio/mp4":"m4a","audio/webm":"webm","audio/ogg":"ogg","audio/flac":"flac","audio/wav":"wav","audio/aac":"aac"}[type.split(";")[0]]||"mp3");
    const trackPath = track => "/tracks/"+encodeURIComponent(track.id);
    const fail = e => { state.error=e.message || "Не удалось выполнить действие"; };
    const visible = Vue.computed(()=>state.external.length?mergeTracks(state.tracks,state.external):state.tracks);
    const selected = Vue.computed(()=>state.lists.find(item=>item.id===state.list));
    const title = Vue.computed(()=>selected.value?.title || ({ library:"Все записи", saved:state.savedTitle || "Избранное", recent:"Недавно слушали" }[state.list] || "Плейлист"));
    const blob = async track => {
        if (!track.url) return library(trackPath(track),{blob:true});
        return deviceFetch(track.url,true,AbortSignal.timeout(45000));
    };

    async function load(append=false, external=false, alternativesOnly=false) {
        request?.abort();
        const controller=request=new AbortController();
        const signal=controller.signal;
        state.busy=true; state.failedTrack=null; state.error=""; state.info="";
        if (!append) {state.tracks=[]; state.external=[]; state.blocked=[]; state.pending=[]; state.more=false;}
        const q=state.q.trim();
        const params=new URLSearchParams({list:state.list,q,offset:state.tracks.length,split:1});
        try {
            const {data,sources,providers=[]}=await library("/library?"+params,{signal});
            if (signal.aborted) return;
            state.connections=Array.isArray(data.connections)?data.connections:[];
            state.connectionHint=data.connectionHint;
            state.savedTitle=data.savedTitle;
            state.subscriptionHint=data.subscriptionHint;
            state.subscriptions=!!data.subscriptions;
            state.providers=providers.slice(0,9).map(p=>p.name);
            state.sources=sources.map(s=>s.name);state.lists=data.lists; state.tracks.push(...data.tracks); state.more=data.more;
            if (external && q.length>=2 && state.list==="library") {
                const tasks = [
                    ...providers.slice(0,9).map(({name},i)=>({
                        name, search:()=>library("/search/"+i+"?"+new URLSearchParams({q}),{signal})
                    })),
                    ...sources.slice(0,8).map(source=>({
                        name:source.name, search:()=>searchSource(source,q,signal)
                    }))
                ];
                if(alternativesOnly) {
                    const index=tasks.findIndex(t=>t.name===alternativesOnly);
                    if(index>=0)tasks.splice(index,1);
                }
                state.pending=tasks.map(t=>t.name);
                await Promise.all(tasks.map(async source=>{
                    try {
                        const items=await source.search();
                        if (!signal.aborted) state.external.push(...items);
                    } catch(e) { if (!signal.aborted) { state.blocked.push(source.name); if(state.connections.some(item=>item.id===source.name && item.connected)) fail(e); } }
                    finally { if (!signal.aborted) state.pending=state.pending.filter(name=>name!==source.name); }
                }));
            }
        } catch(e) { if (!signal.aborted) fail(e); }
        finally { if (!signal.aborted) state.busy=false; }
    }
    function choose(list) {state.list=list; state.q=""; return load();}
    function open(entry,list="library") {state.entry=entry; return choose(list);}
    function edit(dialog,target=null) {state.dialog=dialog; state.target=target; state.error="";state.info="";}
    async function run(task) {
        if (state.sending) return;
        state.sending=true;state.error="";state.info="";
        try { await task(); state.dialog=""; }
        catch(e){ fail(e); }
        finally { state.sending=false; }
    }
    const change=(list,track,add)=>library("/lists/"+list+"/"+track.id,{method:"PUT",data:{add}});
    async function save(track,list="saved",add=true) {
        if (track.importKey && list==="saved" && add) {
            if (!/^[a-f0-9]{64}$/.test(track.importKey)) {state.error="Некорректный ключ записи.";return;}
            await run(async()=>{
                state.importing=track;state.failedTrack=null;
                try {
                    const stored=await library("/imports/"+track.importKey,{method:"POST"});
                    // Keep the playing Audio instance and update the row shared with its queue.
                    Object.assign(track,stored,{url:null,importKey:null,saved:1,source:null});
                    state.info="Добавлено в избранное и общую библиотеку";
                } catch(e) {state.failedTrack=track;throw e;} finally { state.importing=null; }
            });
            return;
        }
        if (track.url) {edit("upload",track);return;}
        await run(async()=>{
            await change(list,track,add);
            if (list==="saved") track.saved=Number(add);
            if (state.list===list) await load();
            state.info=add?"Запись добавлена":"Запись убрана из списка";
        });
    }
    async function upload(file,title,artist) {
        return run(async()=>{
            const data=new FormData();
            let source=file;
            if (!source) {
                try {source=await blob(state.target);}
                catch {throw new Error("Сайт не разрешил загрузку из браузера. Выберите локальный аудиофайл.");}
            }
            data.append("file",source,"track."+extension(source.type));data.append("title",title);data.append("artist",artist);
            const preview=new Audio();
            preview.src=URL.createObjectURL(source);
            try {
                await new Promise((ok,no)=>{
                    preview.onloadedmetadata=ok;
                    preview.onerror=()=>no(new Error("Браузер не смог прочитать аудиофайл."));
                });
                data.append("duration",String(preview.duration));
            } finally { URL.revokeObjectURL(preview.src); }
            await library("/tracks",{method:"POST",data});
            await choose("saved");
        });
    }
    function subscription(url,action="add"){
        return run(async()=>{
            const id=state.target?.id;
            const result=await library("/subscriptions"+(id?"/"+id:""),{method:action==="remove"?"DELETE":"POST",data:{url}});
            await choose(action==="remove"?"library":result.id);
        });
    }
    function playlist(title,isPublic,remove=false,file=null) {
        return run(async()=>{
            const id=state.target?.id;
            const result=await library("/lists"+(id?"/"+id:""),{method:remove?"DELETE":id?"PUT":"POST",data:{title,public:isPublic}});
            if(file && !remove){
                const form=new FormData();form.append("file",file);
                await library("/lists/"+(id||result.id)+"/cover",{method:"POST",data:form});
            }
            await choose(remove?"library":id || result.id);
        });
    }
    let retryTimer, previewPath, startedAt, waitingAt, firstPlay;
    function reportPlayback(event) {
        if (!state.current || !audio.hasAttribute("src")) return;
        const now=performance.now();
        const info={
            event, source:state.current.source || "library", mode:audioUrl?"blob":"stream",
            elapsedMs:Math.round(now-startedAt), waitingMs:waitingAt?Math.round(now-waitingAt):0,
            position:audio.currentTime, readyState:audio.readyState, networkState:audio.networkState,
            errorCode:audio.error?.code, buffered:Array.from({length:audio.buffered.length},
                (_,i)=>[audio.buffered.start(i),audio.buffered.end(i)])
        };
        if (["error","stalled","retry","rejected"].includes(event)) console.warn("[Q.Sock] Media playback",info);
        else console.info("[Q.Sock] Media playback",info);
    }
    audio.onstalled=()=>reportPlayback("stalled");
    audio.onseeked=()=>reportPlayback("seeked");
    function watchPreview() {
        clearTimeout(retryTimer);
        if (!previewPath || audio.paused) return;
        const seq=revision, position=audio.currentTime;
        retryTimer=setTimeout(()=>{
            if (seq!==revision || audio.paused || audio.ended) return;
            if (audio.currentTime>position+0.1) watchPreview();
            else void recoverPreview();
        },12000);
    }
    async function recoverPreview() {
        if (!previewPath) return;
        reportPlayback("retry");
        const path=previewPath, seq=revision, position=audio.currentTime;
        previewPath=null;
        clearTimeout(retryTimer);
        ++intent;
        audio.pause();
        audio.removeAttribute("src");
        audio.load();
        state.loadingAudio=true;
        state.playing=false;
        state.error="";
        try {
            const file=await library(path,{blob:true,signal:playRequest.signal});
            if (seq!==revision) return;
            audio.src=audioUrl=URL.createObjectURL(file);
            if(position>0) audio.currentTime=position;
            await resume();
        } catch(e) {
            if(seq!==revision)return;
            state.loadingAudio=false;
            state.failedTrack=state.current;
            fail(e);
        }
    }
    function release() {
        clearTimeout(retryTimer);
        previewPath=null;
        ++intent;state.loadingAudio=false;playRequest?.abort(); audio.pause();audio.removeAttribute("src");audio.load();state.playing=false;
        if (audioUrl) URL.revokeObjectURL(audioUrl);
        audioUrl=null;state.progress=0;state.duration=0;
    }
    async function play(track,queue=visible.value,autoplay=true) {
        const seq=++revision;
        release();startedAt=performance.now();waitingAt=0;firstPlay=true;state.failedTrack=null;state.current=track;state.loadingAudio=true;state.queue=queue.slice();state.error="";
        try {
            let source;
            playRequest=new AbortController();
            state.duration=track.duration||0;
            const preview = track.importKey && /^[a-f0-9]{64}$/.test(track.importKey);
            if (preview || !track.url) {
                const path = preview ? "/preview/"+track.importKey : trackPath(track);
                try {
                    await library(path+"/play",{method:"POST",signal:playRequest.signal});
                    source=state.entry.dataUrl.replace(/\/library$/, "")+path;
                } catch(e) {
                    if(![404,405].includes(e.status))throw e;
                    source=await library(path,{blob:true,signal:playRequest.signal});
                }
            }
            else if (document.documentElement.dataset.qsockMedia) {
                try {source=await blob(track);} catch {source=track.url;}
            } else source=track.url;
            if (revision!==seq) return;
            if(source instanceof Blob && source.type.startsWith("audio/") && !audio.canPlayType(source.type))
                throw new Error("Браузер не поддерживает "+source.type+". Выберите другую версию трека.");
            if(preview && typeof source==='string') previewPath="/preview/"+track.importKey;
            audio.src=typeof source==='string'?source: (audioUrl=URL.createObjectURL(source));
            if (autoplay) await resume(); else state.loadingAudio=false;
            if (!track.importKey && !track.url && seq===revision && !audio.paused) void change("recent",track,true).catch(fail);
        } catch(e) {
            if(seq!==revision)return;
            state.loadingAudio=false;
            state.failedTrack=track;
            fail(e);
        }
    }
    function alternatives() {
        const track=state.failedTrack;
        if(!track)return;
        state.list="library";
        state.q=track.title.slice(0,100);
        return load(false,true, track.source);
    }
    function step(delta) {
        const q=state.queue;
        if (!q.length) return;
        const i=q.findIndex(t=>t.id===state.current?.id);
        const next=state.shuffle && q.length>1 ? 1+Math.floor(Math.random()*(q.length-1)) : delta;
        void play(q[(i+next+q.length)%q.length],q);
    }
    async function resume() {
        const action=++intent;
        state.loadingAudio=true;
        state.error="";
        try { const started=audio.play(); watchPreview(); await started; }
        catch(e) {
            if(action!==intent)return;
            reportPlayback("rejected");
            if (previewPath && e.name!=="NotAllowedError" && e.name!=="AbortError") return recoverPreview();
            state.error=e.name==="NotAllowedError"?"Нажмите «Играть», чтобы включить звук.":"Не удалось начать воспроизведение. Повторите попытку.";
        } finally { if(action===intent)state.loadingAudio=false; }
    }
    function toggle() {
        if (!state.current) return;
        if (!audio.hasAttribute("src") || audio.error) {
            if(state.loadingAudio){revision++;release();return;}
            return play(state.current,state.queue);
        }
        if (audio.paused) return resume();
        intent++;
        state.loadingAudio=false;
        state.playing=false;
        audio.pause();
    }
    audio.onplaying=()=>{if(!audio.paused){
        if(firstPlay || waitingAt) reportPlayback("playing");
        waitingAt=0;firstPlay=false;state.playing=true;state.loadingAudio=false;}};
    audio.onwaiting=()=>{if(!audio.paused){
        if(!waitingAt){waitingAt=performance.now();reportPlayback("waiting");watchPreview();}
        state.loadingAudio=true;}};
    audio.onpause=()=>{if(audio.paused)state.playing=false;};
    audio.ontimeupdate=()=>state.progress=audio.currentTime;
    audio.ondurationchange=()=>{if(Number.isFinite(audio.duration)&&state.current){
        state.duration=audio.duration;state.current.duration=audio.duration;
    }};
    audio.onended=()=>{if (state.repeat) {audio.currentTime=0;toggle();} else step(1);};
    audio.onerror=()=>{if (audio.error && audio.hasAttribute("src")) {
        reportPlayback("error");
        if (previewPath) { void recoverPreview(); return; }
        state.loadingAudio=false;state.playing=false;state.error="Не удалось воспроизвести запись.";}};
    Vue.watch(()=>state.volume,v=>audio.volume=v);
    function share(chatId) {
        return run(async()=>{
            const track=state.target;
            const ids=[];
            if(track) {
                const media=await blob(track);
                const file=new File([media],track.artist+" — "+track.title+"."+extension(media.type),{type:media.type});
                ids.push((await attach(file,chatId,"music")).id);
            }
            const text=track?"":title.value+"\n"+location.origin+"/chats?playlist="+state.list;
            await api("chats/"+chatId+"/messages",{method:"POST",data:{text,attachmentIds:ids,clientOperationId:operationId()}});
            state.info="Отправлено";
        });
    }
    function status(){
        return run(async()=>{
            const {artist,title}=state.current;
            const current=await api("me");
            Object.assign(me.value,await api("me",{method:"PATCH",data:{userName:current.userName,displayName:current.displayName,
                customStatus:("🎵 "+artist+" — "+title).slice(0,60)}}));
            state.info="Статус обновлён";
        });
    }
    function account(item,file,confirmed){
        return run(async()=>{
            if(!state.connections.includes(item) || !/^[a-z0-9_-]+$/i.test(item.id)) throw new Error("Обновите список подключений.");
            const endpoint="/accounts/"+item.id.toLowerCase();
            const entry=state.entry;
            if(item.connected) await library("/accounts/"+item.id,{method:"DELETE"});
            else if(item.kind==="oauth"){
                const popup=window.open("about:blank","_blank","popup,width=500,height=650");
                if(!popup) throw new Error("Разрешите всплывающие окна для входа.");
                try {
                    const {url}=await library(endpoint+"/start",{method:"POST"});
                    if(!url.startsWith("https://") || new URL(url).origin!==item.origin) throw new Error("Некорректный адрес провайдера.");
                    const data=await new Promise((resolve,reject)=>{
                        const deadline=Date.now()+300000;
                        function done(value){
                            clearInterval(timer);
                            window.removeEventListener("message",receive);
                            if(value?.code) resolve(value);
                            else reject(new Error("Вход отменён или истекло время ожидания."));
                        }
                        function receive(e){
                            if(e.source===popup && e.origin===location.origin && e.data?.type==="qs-module-auth") done(e.data);
                        }
                        const timer=setInterval(()=>{if(popup.closed || Date.now()>deadline) done();},500);
                        window.addEventListener("message",receive);
                        popup.location.replace(url);
                    });
                    if(entry!==state.entry) return;
                    await library(endpoint+"/finish",{method:"POST",data});
                } finally {popup.close();}
            } else if(item.kind==="netscape"){
                if(!confirmed || !file || file.size>65536) throw new Error("Выберите cookies.txt до 64 КБ и подтвердите риск.");
                const cookies=(await file.text()).split(/\r?\n/).map(l=>l.replace(/^#HttpOnly_/,"")).filter(l=>l.trim()&&!l.startsWith("#"));
                const domain=item.domain.toLowerCase();
                if(!cookies.length || cookies.some(line=>{
                    const host=line.split("\t")[0].toLowerCase().replace(/^\./,"");
                    return host!==domain && !host.endsWith("."+domain);
                })) throw new Error("Экспортируйте cookies только для "+domain);
                if(entry!==state.entry) return;
                await library(endpoint,{method:"POST",data:{cookies:cookies.join("\n"),confirmed}});
            }
            close();
            await choose("library");
        });
    }
    function close(){revision++;release();state.failedTrack=null;state.current=null;state.queue=[];}
    Vue.onUnmounted(()=>{request?.abort();close();});
    const time=t=>Math.floor(t/60)+":"+String(Math.floor(t%60)).padStart(2,"0");
    const scope=Vue.computed(()=>({player:{
        shuffle:state.shuffle, repeat:state.repeat, volume:state.volume,
        info:state.current?.artist+" · "+(state.loadingAudio?"Загрузка…":time(state.progress)+" / "+time(state.duration)),
        current:state.current, progress:state.progress, duration:state.duration,
        playIcon:state.loadingAudio?"CloseOutlined":state.playing?"PauseOutlined":"PlayArrowOutlined",
        playLabel:state.loadingAudio?"Отменить загрузку":state.playing?"Пауза":"Играть",
        subtitle:state.loadingAudio?"Загрузка…":state.current?.artist
    }}));
    function dispatch(id,value){
        switch(id){
            case "player.volume": if(Number.isFinite(value)) state.volume=Math.min(1,Math.max(0,value)); break;
            case "player.shuffle": state.shuffle=!state.shuffle; break;
            case "player.repeat": state.repeat=!state.repeat; break;
            case "player.status": return status();
            case "player.toggle": return toggle();
            case "player.previous": return step(-1);
            case "player.next": return step(1);
            case "player.close": return close();
            case "player.seek": if(Number.isFinite(value))audio.currentTime=Math.min(state.duration,Math.max(0,value)); break;
        }
    }
    return Vue.reactive({scope,dispatch,account,alternatives,state,visible,selected,title,load,choose,open,edit,save,upload,playlist,share,play,toggle,step,
        close,seek:value=>audio.currentTime=Number(value),subscription,status});
}
