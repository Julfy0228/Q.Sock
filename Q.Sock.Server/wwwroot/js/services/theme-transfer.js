let encoder, decoder;
function library(file, globalName) {
    return new Promise((resolve, reject) => {
        if (window[globalName]) {
            resolve(window[globalName]);
            return;
        }
        const script = document.createElement("script");
        script.src = "/lib/theme/" + file;
        script.onload = () => resolve(window[globalName]);
        script.onerror = () => { script.remove(); reject(new Error("Не удалось загрузить обработчик QR-кода.")); };
        document.head.append(script);
    });
}

export async function makeQr(json) {
    encoder ??= library("qrcode-generator.js", "qrcode").catch(error => { encoder = null; throw error; });
    const createCode = await encoder;
    const code = createCode(0,"M");
    code.addData(json.replace(/[^\x00-\x7F]/g, character => "\\u" + character.charCodeAt(0).toString(16).padStart(4,"0")));
    code.make();
    const modules = code.getModuleCount();
    const unit = 8, margin = 4;
    const canvas = document.createElement("canvas");
    canvas.width = canvas.height = (modules + margin*2)*unit;
    const context = canvas.getContext("2d");
    context.fillStyle = "#FFFFFF";
    context.fillRect(0,0,canvas.width,canvas.height);
    context.fillStyle = "#000000";
    for (let row=0; row<modules; row++) {
        for (let col=0; col<modules; col++) {
            if (code.isDark(row,col)) context.fillRect((col+margin)*unit,(row+margin)*unit,unit,unit);
        }
    }
    return canvas.toDataURL("image/png");
}

export async function qrReader(maxSize=1500) {
    decoder ??= library("jsQR.js", "jsQR").catch(error => { decoder = null; throw error; });
    const decode = await decoder;
    const canvas = document.createElement("canvas");
    const context = canvas.getContext("2d",{willReadFrequently:true});
    return (source, width, height) => {
        if (!width || !height) return null;
        const scale = Math.min(1, maxSize/Math.max(width,height));
        canvas.width = Math.max(1,Math.floor(width*scale));
        canvas.height = Math.max(1,Math.floor(height*scale));
        context.drawImage(source,0,0,canvas.width,canvas.height);
        return decode(context.getImageData(0,0,canvas.width,canvas.height).data, canvas.width, canvas.height)?.data ?? null;
    };
}

export function downloadTheme(url, name, extension) {
    const link = document.createElement("a");
    const filename = name.replace(/[<>:"/\\|?*\x00-\x1f]/g,"_").trim() || "Q.Sock";
    link.download = filename + extension;
    link.href = url;
    link.click();
}

