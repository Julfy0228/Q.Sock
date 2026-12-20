const binding = /^\{(data|values|player|item|state)(?:\.[a-zA-Z0-9_]+)*\}$/;
export function resolveUi(value, scope) {
    if (typeof value !== "string" || !binding.test(value)) return value;
    let obj=scope;
    for(const key of value.slice(1,-1).split(".")){
        if(key.startsWith("_") || key==="constructor" || key==="prototype" || obj==null || !Object.hasOwn(obj,key)) return undefined;
        obj=obj[key];
    }
    return obj;
}
export function fieldKey(path) {
    return /^\{values\.([A-Za-z][A-Za-z0-9_]{0,63})\}$/.exec(path)?.[1];
}
export function safeResource(value) {
    if(typeof value!=="string" || !value.startsWith("/") || /[\\#]/.test(value))return;
    const url=new URL(value,location.origin);
    if(url.origin===location.origin) return url.href;
}
