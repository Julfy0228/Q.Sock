import {deviceFetch} from "./deviceFetch.js";
import { api, attach, operationId } from "../chat-api.js";
import { moduleApi } from "../modules/module-contract.js";
import { mergeTracks, searchSource } from "./sources.js";

export function useLibrary(me) {
    const state = Vue.reactive({ entry:null, lists:[], list:"library", q:"", tracks:[], external:[], busy:false,
        blocked:[], error:"", info:"", more:false, current:null, playing:false, progress:0, duration:0,
        volume:0.65, shuffle:false, repeat:false, sync:null, queue:[], dialog:"", target:null, sending:false });
    let request, revision=0, syncTimer, audioUrl, pollBusy=false;
    const audio = new Audio();
    audio.referrerPolicy='no-referrer';
    audio.volume=state.volume;
    const library = (path="", options) => moduleApi(state.entry.moduleId,state.entry.dataUrl.replace(/\/library$/,"")+path,{},options);
    const trackPath = track => "/tracks/"+encodeURIComponent(track.id);
    const fail = e => { state.error=e.message || "Не удалось выполнить действие"; };
    const visible = Vue.computed(()=>state.external.length?mergeTracks(state.tracks,state.external):state.tracks);
    const selected = Vue.computed(()=>state.lists.find(item=>item.id===state.list));
    const title = Vue.computed(()=>selected.value?.title || ({ library:"Все записи", saved:"Моя музыка", recent:"Недавно слушали" }[state.list] || "Плейлист"));
    const blob = async track => {
        if (!track.url) return library(trackPath(track),{blob:true});
        return deviceFetch(track.url,true,AbortSignal.timeout(45000));
    };

    async function load(append=false, external=false) {
        request?.abort();
        const controller=request=new AbortController();
        const signal=controller.signal;
        state.busy=true; state.error=""; state.info="";
        if (!append) {state.tracks=[]; state.external=[]; state.blocked=[]; state.more=false;}
        const q=state.q.trim();
        const params=new URLSearchParams({list:state.list,q,offset:state.tracks.length});
        try {
            const {data,sources}=await library("/library?"+params,{signal});
            if (signal.aborted) return;
            state.sources=sources.map(s=>s.name);state.lists=data.lists; state.tracks.push(...data.tracks); state.more=data.more;
            if (external && q.length>=2 && state.list==="library") {
                await Promise.all(sources.slice(0,8).map(async source=>{
                    try {
                        const items=await searchSource(source,q,signal);
                        if (!signal.aborted) state.external.push(...items);
                    } catch { if (!signal.aborted) state.blocked.push(source.name); }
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
                catch {throw new Error("Сайт не разрешил загрузку из браузера. Выберите локальный MP3.");}
            }
            if (source.size>24*1024*1024) throw new Error("Максимальный размер — 24 МБ.");
            data.append("file",source,"track.mp3");data.append("title",title);data.append("artist",artist);
            const preview=new Audio();
            preview.src=URL.createObjectURL(source);
            try {
                await new Promise((ok,no)=>{
                    preview.onloadedmetadata=ok;
                    preview.onerror=()=>no(new Error("Не удалось прочитать MP3."));
                });
                data.append("duration",String(preview.duration));
            } finally { URL.revokeObjectURL(preview.src); }
            await library("/tracks",{method:"POST",data});
            await choose("saved");
        });
    }
    function playlist(title,isPublic,remove=false) {
        return run(async()=>{
            const id=state.target?.id;
            const result=await library("/lists"+(id?"/"+id:""),{method:remove?"DELETE":id?"PUT":"POST",data:{title,public:isPublic}});
            await choose(remove?"library":id || result.id);
        });
    }
    function release() {
        audio.pause();audio.removeAttribute("src");
        if (audioUrl) URL.revokeObjectURL(audioUrl);
        audioUrl=null;state.progress=0;state.duration=0;
    }
    async function play(track,queue=visible.value,autoplay=true) {
        const seq=++revision;
        release();state.current=track;state.queue=queue.slice();state.error="";
        try {
            let source;
            if (!track.url) source=await blob(track);
            else if (document.documentElement.dataset.qsockMusic) {
                try {source=await blob(track);} catch {source=track.url;}
            } else source=track.url;
            if (revision!==seq) return;
            audio.src=typeof source==='string'?source: (audioUrl=URL.createObjectURL(source));
            if (autoplay) await audio.play();
            if (!track.url && seq===revision) void change("recent",track,true).catch(fail);
        } catch(e) { if (seq===revision) fail(e); }
    }
    function step(delta) {
        const q=state.queue;
        if (!q.length) return;
        const i=q.findIndex(t=>t.id===state.current?.id);
        const next=state.shuffle && q.length>1 ? 1+Math.floor(Math.random()*(q.length-1)) : delta;
        void play(q[(i+next+q.length)%q.length],q);
    }
    function toggle() { if (audio.paused) audio.play().catch(fail); else audio.pause(); }
    audio.onplay=()=>state.playing=true;
    audio.onpause=()=>state.playing=false;
    audio.ontimeupdate=()=>state.progress=audio.currentTime;
    audio.ondurationchange=()=>state.duration=Number.isFinite(audio.duration)?audio.duration:0;
    audio.onended=()=>{if (state.sync?.guest) return; if (state.repeat) {audio.currentTime=0;toggle();} else step(1);};
    audio.onerror=()=>{if (audio.hasAttribute("src")) state.error="Не удалось воспроизвести запись.";};
    Vue.watch(()=>state.volume,v=>audio.volume=v);
    function stopSync(){
        const session=state.sync;
        state.sync=null;clearInterval(syncTimer);
        if(session && !session.guest) void library("/sessions/"+session.id,{method:"DELETE"}).catch(fail);
    }
    function sync(id,guest) {
        stopSync();
        state.sync={id,guest};
        const session=state.sync;
        async function tick(){
            if(pollBusy || state.sync!==session) return;
            pollBusy=true;
            try {
                const path="/sessions/"+id;
                if(!guest){
                    if(!state.current || state.current.url) throw new Error("Выберите трек из библиотеки сервера.");
                    await library(path,{method:"PUT",data:{hash:state.current.id,position:audio.currentTime,playing:!audio.paused}});
                } else {
                    const {track}=await library(path);
                    if (state.sync!==session) return;
                    if(!track) throw new Error("В этом чате сейчас нет ведущего.");
                    if (state.current?.id!==track.id) await play(track,[track],false);
                    if (state.sync!==session) return;
                    if(Math.abs(audio.currentTime-track.position)>1.2) audio.currentTime=track.position;
                    if(track.playing && audio.paused) await audio.play();
                    if(!track.playing) audio.pause();
                }
            } catch(e) {if(state.sync===session){stopSync();fail(e);}}
            finally {pollBusy=false;}
        }
        syncTimer=setInterval(tick,3000); void tick(); state.dialog="";
    }
    function share(chatId) {
        return run(async()=>{
            const track=state.target;
            const ids=[];
            if(track) {
                const file=new File([await blob(track)],track.artist+" — "+track.title+".mp3",{type:"audio/mpeg"});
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
    function close(){revision++;stopSync();release();state.current=null;state.queue=[];}
    Vue.onUnmounted(()=>{request?.abort();close();});
    return Vue.reactive({state,visible,selected,title,load,choose,open,edit,save,upload,playlist,share,play,toggle,step,
        close,seek:value=>audio.currentTime=Number(value),sync,stopSync,status});
}
