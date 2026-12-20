export async function deviceFetch(url,audio,signal) {
    if (document.documentElement.dataset.qsockMedia==="1") {
        const id=crypto.randomUUID();
        const result=await new Promise((resolve,reject)=>{
            function cancel(){cleanup();reject(new Error("Источник не ответил."));}
            function cleanup(){window.removeEventListener("message",receive);signal.removeEventListener("abort",cancel);}
            function receive(event){
                if(event.source!==window || event.origin!==location.origin || event.data?.type!=="qsock-result" || event.data.id!==id)return;
                cleanup();
                resolve(event.data.result);
            }
            signal.throwIfAborted();
            signal.addEventListener("abort",cancel,{once:true});
            window.addEventListener("message",receive);
            window.postMessage({type:"qsock-source",id,url,audio},location.origin);
        });
        if(!result?.error) return audio ? new Blob(result.parts.map(p=>Uint8Array.from(atob(p),c=>c.charCodeAt(0))),{type:"audio/mpeg"}) : result;
    }
    const response=await fetch(url,{ credentials:"omit",referrerPolicy:"no-referrer",signal });
    if(!response.ok) throw new Error("Источник недоступен");
    return audio ? response.blob() : {text:await response.text(),url:response.url};
}
