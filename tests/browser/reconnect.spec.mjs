import {test,expect} from "@playwright/test";
import {clickCallControl} from "./call-helpers.mjs";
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
    // Observe the actual native WebSocket without replacing its transport.
    // The test closes only a LiveKit socket, never the application's hub.
    const mediaEndpoint=new URL(process.env.QSOCK_BROWSER_LIVEKIT_URL);
    await page.addInitScript(({host})=>{
        const sockets=[];
        const Native=window.WebSocket;
        window.WebSocket=new Proxy(Native,{
            construct(target,args,newTarget){
                const socket=Reflect.construct(target,args,newTarget);
                const url=new URL(socket.url);
                if(url.host===host && url.pathname.split("/").includes("rtc"))sockets.push(socket);
                return socket;
            }
        });
        Object.defineProperty(window,"__qsockTestMediaSockets",{value:sockets});
    },{host:mediaEndpoint.host});
    await page.goto(chatPath);
    await expect(button(page,"Подключиться к звонку")).toBeVisible();
    const socketState=()=>page.evaluate(()=> (window.__qsockTestMediaSockets??[]).map(socket=>socket.readyState));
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
        await expect.poll(async()=> (await socketState()).some(state=>state===1),{timeout:10000}).toBe(true);
        const initialCount=(await socketState()).length;
        await page.evaluate(()=>{
            const socket=window.__qsockTestMediaSockets.filter(socket=>socket.readyState===WebSocket.OPEN).at(-1);
            if(!socket)throw new Error("No open LiveKit signaling socket");
            // Browsers allow application close codes in the 3000–4999 range.
            socket.close(4000,"CI signaling interruption");
        });
        await expect.poll(async()=> (await socketState()).slice(initialCount).some(state=>state===1),{timeout:45000}).toBe(true);
        await expect.poll(async()=> (await socketState()).slice(0,initialCount).every(state=>state===3),{timeout:15000}).toBe(true);
        for(const participant of [page,peer]){
            await expect(stage(participant)).toBeVisible({timeout:30000});
            await expect(status(participant)).toHaveText(/^\d+:\d{2}$/,{timeout:30000});
            await expect.poll(()=>remoteAudio(participant),{timeout:30000}).toBe(true);
        }
        const after=(await request(page,"calls")).body.filter(item=>item.chatId===chatId);
        expect(after.map(item=>item.id)).toEqual([call.id]);
        await clickCallControl(stage(page), "Завершить звонок");
        await expect(stage(peer)).toHaveCount(0,{timeout:30000});
        expect(errors).toEqual([]);
    }finally{await other.close();}
});
