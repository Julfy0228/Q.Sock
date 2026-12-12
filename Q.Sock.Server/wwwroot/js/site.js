import { app } from "./app.js";
import { createThemePicker } from "./services/theme-picker.js";
import { setBrowserIcon } from "./services/browser-icon.js";

window.addEventListener("qsock:theme", () => setBrowserIcon());

async function start(){
    const boot=document.getElementById("boot-status");
    try{
        app.config.globalProperties.$themes=createThemePicker();
        // A slow theme download must not hide the entire application.
        let timer;
        try{
            await Promise.race([window.qsockThemes.ready,new Promise(resolve=>timer=setTimeout(resolve,3000))]);
        }catch(error){console.warn("Тема недоступна",error);}
        finally{clearTimeout(timer);}
        setBrowserIcon();
        app.mount("#app");
        boot?.remove();
    }catch(error){
        console.error("Не удалось запустить Q.Sock",error);
        if(boot)boot.querySelector("p").textContent="Не удалось загрузить Q.Sock. Обновите страницу.";
    }
}
void start();
