import {test,expect} from "@playwright/test";
import {login,request} from "./plugin-helpers.mjs";

const button=(page,name)=>page.getByRole("button",{name,exact:true});
const stage=page=>page.locator(".call-stage");
const tiles=page=>stage(page).locator(".call-tile");
const audioCount=page=>page.evaluate(()=>document.querySelectorAll("body > audio").length);
const remoteVideo=page=>stage(page).locator("video").evaluateAll(videos=>videos.some(
    video=>video.videoWidth>0&&video.readyState>=2&&video.srcObject?.getVideoTracks().some(track=>track.readyState==="live")));

test("group call rings selected members, transmits screen and enforces moderation",async({page,browser})=>{
    test.skip(!process.env.QSOCK_BROWSER_LIVEKIT_URL,"Requires an isolated LiveKit instance");
    test.setTimeout(150000);
    const errors=[];
    page.on("pageerror",error=>errors.push(error.message));
    await page.context().grantPermissions(["microphone","camera"]);
    // Only the OS display picker is substituted. LiveKit signaling, publishing,
    // decoding and remote playback use real browser WebRTC connections.
    await page.addInitScript(()=>{
        Object.defineProperty(navigator.mediaDevices,"getDisplayMedia",{configurable:true,value:async()=>{
            const canvas=document.createElement("canvas");
            canvas.width=640;canvas.height=360;
            const ctx=canvas.getContext("2d");
            let frame=0;
            const draw=()=>{
                ctx.fillStyle=frame++%2?"#0055aa":"#dd8800";
                ctx.fillRect(0,0,640,360);
            };
            draw();
            const stream=canvas.captureStream(10);
            const timer=setInterval(draw,100);
            const track=stream.getVideoTracks()[0];
            const stop=track.stop.bind(track);
            track.stop=()=>{clearInterval(timer);stop();};
            track.addEventListener("ended",()=>clearInterval(timer),{once:true});
            return stream;
        }});
    });
    await login(page,"browseradmin","browser admin password");
    const users=[];
    for(const [name,displayName] of [["groupring","Group invited peer"],["groupsilent","Group silent peer"]]){
        const created=await request(page,"admin/users","POST",{userName:name,displayName,password:"browser group peer password"});
        expect(created.status).toBeLessThan(300);
        expect(created.body.id).toBeTruthy();
        users.push(created.body.id);
    }
    const created=await request(page,"chats","POST",{type:"group",name:"Browser group call",userIds:users});
    expect(created.status).toBeLessThan(300);
    expect(created.body.id).toBeTruthy();
    const chatId=created.body.id;
    const chatPath="/chats?id="+chatId;
    await page.goto(chatPath);
    await expect(button(page,"Подключиться к звонку")).toBeVisible();

    const contexts=[];
    try{
        const peers=[];
        for(const user of ["groupring","groupsilent"]){
            const context=await browser.newContext({baseURL:"https://localhost:7443",ignoreHTTPSErrors:true,viewport:{width:1280,height:800},permissions:["microphone","camera"]});
            contexts.push(context);
            const peer=await context.newPage();
            peers.push(peer);
            peer.on("pageerror",error=>errors.push(error.message));
            await login(peer,user,"browser group peer password");
            await peer.goto(chatPath);
            await expect(button(peer,"Подключиться к звонку")).toBeVisible();
        }
        const [invited,silent]=peers;
        await button(page,"Подключиться к звонку").click();
        const dialog=page.getByRole("dialog",{name:"Кому позвонить"});
        await expect(dialog.getByRole("checkbox",{name:"Все участники",exact:true})).toBeChecked();
        await dialog.locator(".call-recipient-list label").filter({hasText:"Group silent peer"}).getByRole("checkbox").uncheck();
        await dialog.getByRole("button",{name:"Позвонить",exact:true}).click();
        await expect(stage(page)).toBeVisible({timeout:30000});
        await expect(invited.locator(".chat-incoming")).toBeVisible({timeout:30000});
        await button(invited,"Принять звонок").click();
        await expect(tiles(page)).toHaveCount(2,{timeout:30000});
        await expect(tiles(invited)).toHaveCount(2,{timeout:30000});
        await expect(silent.locator(".chat-incoming")).toHaveCount(0);
        const calls=await request(page,"calls");
        const call=calls.body.find(item=>item.chatId===chatId&&item.status==="live");
        expect(call?.id).toBeTruthy();
        const callId=call.id;
        // An uninvited group member is allowed to join the existing room.
        await expect.poll(async()=> (await request(silent,"calls")).body.some(item=>item.id===callId),{timeout:15000}).toBe(true);
        await button(silent,"Подключиться к звонку").click();
        for(const participant of [page,invited,silent]){
            await expect(tiles(participant)).toHaveCount(3,{timeout:30000});
            await expect.poll(()=>audioCount(participant),{timeout:30000}).toBe(2);
        }
        // A regular member cannot moderate the other participant.
        expect((await request(invited,"calls/"+callId+"/members/"+users[1]+"/mute","POST")).status).toBe(403);
        const target=tiles(page).filter({hasText:"Group invited peer"});
        await expect(target).toHaveCount(1,{timeout:30000});
        await target.click({button:"right"});
        await target.getByRole("button",{name:"Отключить микрофон",exact:true}).click();
        await expect(stage(invited).getByRole("button",{name:"Микрофон отключён модератором",exact:true})).toBeDisabled({timeout:30000});
        await target.getByRole("button",{name:"Разрешить микрофон",exact:true}).click();
        await expect(stage(invited).getByRole("button",{name:"Микрофон",exact:true})).toBeEnabled({timeout:30000});

        const share=stage(page).getByRole("button",{name:"Демонстрация экрана",exact:true});
        await share.click();
        await expect(share).toHaveAttribute("aria-pressed","true",{timeout:30000});
        const quality=stage(page).getByRole("combobox",{name:"Качество демонстрации",exact:true});
        await expect(quality).toBeVisible();
        for(const participant of peers)
            await expect.poll(()=>remoteVideo(participant),{timeout:30000}).toBe(true);
        await stage(page).hover({position:{x:10,y:10}});
        await share.click();
        await expect(share).toHaveAttribute("aria-pressed","false",{timeout:30000});
        await expect(quality).toHaveCount(0);
        for(const participant of peers)
            await expect(stage(participant).locator("video")).toHaveCount(0,{timeout:30000});

        await stage(invited).hover({position:{x:10,y:10}});
        await stage(invited).getByRole("button",{name:"Отключиться",exact:true}).click();
        await expect(stage(invited)).toHaveCount(0);
        await expect(tiles(page)).toHaveCount(2,{timeout:30000});
        await expect(tiles(silent)).toHaveCount(2,{timeout:30000});
        expect((await request(page,"calls")).body.some(item=>item.id===callId&&item.status==="live")).toBe(true);
        expect((await request(invited,"calls/"+callId+"/end","POST")).status).toBe(403);
        expect((await request(page,"calls/"+callId+"/end","POST")).status).toBe(204);
        await expect(stage(page)).toHaveCount(0,{timeout:30000});
        await expect(stage(silent)).toHaveCount(0,{timeout:30000});
        expect((await request(page,"calls")).body.some(item=>item.id===callId)).toBe(false);
        expect(errors).toEqual([]);
    }finally{
        for(const context of contexts)await context.close();
    }
});
