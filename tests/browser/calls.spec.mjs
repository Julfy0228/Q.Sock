import {test,expect} from "@playwright/test";

const login=async(page,user,password)=>{
    await page.goto("/login");
    await page.locator("#login").fill(user);
    await page.locator("#password").fill(password);
    await page.getByRole("button",{name:"Войти",exact:true}).click();
    await expect(page).toHaveURL(/\/chats(?:\?|$)/);
    await expect(page.locator(".chat-workspace")).toBeVisible();
};
const button=(page,name)=>page.getByRole("button",{name,exact:true});
const stage=page=>page.locator(".call-stage");
const status=page=>page.locator(".direct-call-heading p");
const remoteAudio=page=>page.evaluate(()=>Array.from(document.querySelectorAll("audio")).some(
    audio=>audio.srcObject instanceof MediaStream && audio.srcObject.getAudioTracks().some(track=>track.readyState==="live" && !track.muted)));
const liveCalls=page=>page.evaluate(async()=>{
    const {api}=await import("/js/chat/chat-api.js");
    return (await api("calls")).filter(call=>call.status==="live");
});

test("private calls exchange real LiveKit media, hang up and decline",async({page,browser})=>{
    test.skip(!process.env.QSOCK_BROWSER_LIVEKIT_URL,"Requires an isolated LiveKit instance");
    test.setTimeout(120000);
    const errors=[];
    page.on("pageerror",error=>errors.push(error.message));
    await page.context().grantPermissions(["microphone","camera"]);
    await login(page,"browseradmin","browser admin password");
    const peer=await page.evaluate(async()=>{
        const {api}=await import("/js/chat/chat-api.js");
        return api("admin/users",{method:"POST",data:{userName:"callpeer",displayName:"Call test peer",password:"browser call peer password"}});
    });
    expect(peer.id).toBeTruthy();
    await button(page,"Новый чат").click();
    await page.getByPlaceholder("Имя или @логин").fill("callpeer");
    await page.locator(".chat-user-results button").filter({hasText:"Call test peer"}).click();
    await expect(page).toHaveURL(/\/chats\?id=[a-f0-9-]+/);
    const chatPath=new URL(page.url()).pathname+new URL(page.url()).search;
    const other=await browser.newContext({baseURL:"https://localhost:7443",ignoreHTTPSErrors:true,viewport:{width:1280,height:800},permissions:["microphone","camera"]});
    try{
        const receiver=await other.newPage();
        receiver.on("pageerror",error=>errors.push(error.message));
        await login(receiver,"callpeer","browser call peer password");
        await receiver.goto(chatPath);
        await expect(receiver.getByRole("textbox",{name:"Сообщение",exact:true})).toBeVisible();

        await button(page,"Подключиться к звонку").click();
        await expect(status(page)).toHaveText("Ожидание собеседника…",{timeout:30000});
        await expect(receiver.locator(".chat-incoming")).toBeVisible({timeout:30000});
        await button(receiver,"Принять звонок").click();
        for(const participant of [page,receiver]){
            await expect(stage(participant)).toBeVisible({timeout:30000});
            await expect(status(participant)).toHaveText(/^\d+:\d{2}$/,{timeout:30000});
            await expect.poll(()=>remoteAudio(participant),{timeout:30000}).toBe(true);
        }

        const mic=stage(page).getByRole("button",{name:"Микрофон",exact:true});
        await expect(mic).toHaveAttribute("aria-pressed","true");
        await mic.click();
        await expect(mic).toHaveAttribute("aria-pressed","false");
        await mic.click();
        await expect(mic).toHaveAttribute("aria-pressed","true");
        await stage(page).getByRole("button",{name:"Камера",exact:true}).click();
        await expect.poll(()=>receiver.locator(".call-stage video").evaluateAll(videos=>videos.some(video=>video.videoWidth>0&&video.readyState>=2)),{timeout:30000}).toBe(true);
        await stage(page).getByRole("button",{name:"Камера",exact:true}).click();

        await stage(receiver).getByRole("button",{name:"Завершить звонок",exact:true}).click();
        await expect(stage(page)).toHaveCount(0,{timeout:30000});
        await expect(stage(receiver)).toHaveCount(0);
        await expect.poll(()=>liveCalls(page),{timeout:15000}).toEqual([]);
        // Reload both sessions to remove stale list state before testing the next call.
        await page.reload();
        await receiver.reload();
        await expect(receiver.getByRole("textbox",{name:"Сообщение",exact:true})).toBeVisible();
        await button(page,"Подключиться к звонку").click();
        await expect(status(page)).toHaveText("Ожидание собеседника…",{timeout:30000});
        await expect(receiver.locator(".chat-incoming")).toBeVisible({timeout:30000});
        await button(receiver,"Отклонить звонок").click();
        await expect(receiver.locator(".chat-incoming")).toHaveCount(0);
        await expect(stage(page)).toHaveCount(0,{timeout:30000});
        await expect.poll(()=>liveCalls(page),{timeout:15000}).toEqual([]);
        expect(errors).toEqual([]);
    }finally{await other.close();}
});
