import {test,expect} from "@playwright/test";
import {login,request} from "./plugin-helpers.mjs";

const button=(page,name)=>page.getByRole("button",{name,exact:true});
const stage=page=>page.locator(".call-stage");
const status=page=>page.locator(".direct-call-heading p");
const remoteAudio=page=>page.evaluate(()=>Array.from(document.querySelectorAll("body > audio")).some(
    audio=>audio.srcObject instanceof MediaStream && audio.srcObject.getAudioTracks().some(track=>track.readyState==="live"&&!track.muted)));

test("private call restores signaling after an unexpected WebSocket closure",async({page,browser})=>{
    test.skip(!process.env.QSOCK_BROWSER_LIVEKIT_URL,"Requires an isolated LiveKit instance");
    test.setTimeout(120000);
    const errors=[];
    page.on("pageerror",error=>errors.push(error.message));
    await page.context().grantPermissions(["microphone"]);
    await login(page,"browseradmin","browser admin password");
    const created=await request(page,"admin/users","POST",{userName:"reconnectpeer",displayName:"Reconnect peer",password:"browser reconnect password"});
    expect(created.status).toBeLessThan(300);
    const chat=await request(page,"chats","POST",{type:"direct",name:"",userIds:[created.body.id]});
    expect(chat.status).toBeLessThan(300);
    const chatId=chat.body.id;
    const chatPath="/chats?id="+chatId;
    await page.goto(chatPath);
    await expect(button(page,"Подключиться к звонку")).toBeVisible();

    // Proxy only the real LiveKit signaling socket. The Q.Sock hub and WebRTC
    // media transports are not intercepted. Close the initial signaling socket
    // from the transport, not via a user-initiated hangup or a mocked SDK event.
    const host=new URL(process.env.QSOCK_BROWSER_LIVEKIT_URL).host;
    const sockets=[];
    await page.routeWebSocket(url=>url.host===host&&url.pathname.startsWith("/rtc"),socket=>{
        sockets.push(socket);
        socket.connectToServer();
    });
    const other=await browser.newContext({baseURL:"https://localhost:7443",ignoreHTTPSErrors:true,permissions:["microphone"]});
    try{
        const peer=await other.newPage();
        peer.on("pageerror",error=>errors.push(error.message));
        await login(peer,"reconnectpeer","browser reconnect password");
        await peer.goto(chatPath);
        await expect(button(peer,"Подключиться к звонку")).toBeVisible();
        await button(page,"Подключиться к звонку").click();
        await expect(status(page)).toHaveText("Ожидание собеседника…",{timeout:30000});
        await expect(peer.locator(".chat-incoming")).toBeVisible({timeout:30000});
        await button(peer,"Принять звонок").click();
        for(const participant of [page,peer]){
            await expect(status(participant)).toHaveText(/^\d+:\d{2}$/,{timeout:30000});
            await expect.poll(()=>remoteAudio(participant),{timeout:30000}).toBe(true);
        }
        const calls=(await request(page,"calls")).body;
        const call=calls.find(item=>item.chatId===chatId);
        expect(call?.id).toBeTruthy();
        expect(sockets.length).toBeGreaterThan(0);
        const initialCount=sockets.length;
        await sockets.at(-1).close({code:1011,reason:"CI signaling interruption"});
        await expect.poll(()=>sockets.length,{timeout:45000}).toBeGreaterThan(initialCount);
        for(const participant of [page,peer]){
            await expect(stage(participant)).toBeVisible({timeout:30000});
            await expect(status(participant)).toHaveText(/^\d+:\d{2}$/,{timeout:30000});
            await expect.poll(()=>remoteAudio(participant),{timeout:30000}).toBe(true);
        }
        const after=(await request(page,"calls")).body.filter(item=>item.chatId===chatId);
        expect(after.map(item=>item.id)).toEqual([call.id]);
        await stage(page).getByRole("button",{name:"Завершить звонок",exact:true}).click();
        await expect(stage(peer)).toHaveCount(0,{timeout:30000});
        expect(errors).toEqual([]);
    }finally{await other.close();}
});
