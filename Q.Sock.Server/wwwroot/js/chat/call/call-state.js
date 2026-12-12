export function participantUserId(identity) {
    const value=typeof identity==="string"?identity.split(":")[0].toLowerCase():"";
    if (/^[0-9a-f]{32}$/.test(value)) return value.replace(/^(.{8})(.{4})(.{4})(.{4})(.{12})$/,"$1-$2-$3-$4-$5");
    return /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/.test(value)?value:null;
}
export function directCallStatus(phase,hasPeer,answeredAt,now){
    if(phase==="reconnecting")return "Переподключение…";
    if(phase==="disconnected")return "Связь прервана";
    if(phase!=="connected")return "Подключение…";
    if(!hasPeer)return answeredAt==null?"Ожидание собеседника…":"Собеседник отключился";
    const seconds=Math.max(0,Math.floor((now-(answeredAt??now))/1000));
    const hours=Math.floor(seconds/3600), minutes=Math.floor(seconds/60)%60;
    const suffix=String(seconds%60).padStart(2,"0");
    return hours?hours+":"+String(minutes).padStart(2,"0")+":"+suffix:minutes+":"+suffix;
}
