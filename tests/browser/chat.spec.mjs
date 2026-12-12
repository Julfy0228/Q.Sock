import {test,expect} from "@playwright/test";

const login=async(page,user,password)=>{
    await page.goto("/login");
    await page.locator("#login").fill(user);
    await page.locator("#password").fill(password);
    await page.getByRole("button",{name:"Войти",exact:true}).click();
    await expect(page).toHaveURL(/\/chats(?:\?|$)/);
    await expect(page.locator(".chat-workspace")).toBeVisible();
};
const message=(page,text)=>page.locator(".chat-message").filter({hasText:text});
async function send(page,text){
    await page.getByRole("textbox",{name:"Сообщение",exact:true}).fill(text);
    await page.getByRole("button",{name:"Отправить",exact:true}).click();
    await expect(message(page,text)).toBeVisible();
}

test("two browser sessions exchange, edit and receive media messages",async({page,browser})=>{
    test.setTimeout(90000);
    const errors=[];
    page.on("pageerror",error=>errors.push(error.message));
    await page.context().grantPermissions(["microphone"]);
    await login(page,"browseradmin","browser admin password");
    // Seed only the peer account through the authorized API; exercise chat creation in the UI.
    const peer=await page.evaluate(async()=>{
        const {api}=await import("/js/chat/chat-api.js");
        return api("admin/users",{method:"POST",data:{userName:"chatpeer",displayName:"Chat test peer",password:"browser peer password"}});
    });
    expect(peer.id).toBeTruthy();
    await page.getByRole("button",{name:"Новый чат",exact:true}).click();
    await page.getByPlaceholder("Имя или @логин").fill("chatpeer");
    await page.locator(".chat-user-results button").filter({hasText:"Chat test peer"}).click();
    await expect(page).toHaveURL(/\/chats\?id=[a-f0-9-]+/);
    const chatPath=new URL(page.url()).pathname+new URL(page.url()).search;

    const other=await browser.newContext({ignoreHTTPSErrors:true,viewport:{width:1280,height:800}});
    try{
        const receiver=await other.newPage();
        receiver.on("pageerror",error=>errors.push(error.message));
        await login(receiver,"chatpeer","browser peer password");
        await receiver.goto(chatPath);
        await expect(receiver.getByRole("textbox",{name:"Сообщение",exact:true})).toBeVisible();
        await send(page,"First browser message");
        await expect(message(receiver,"First browser message")).toBeVisible();
        await send(page,"Second browser message");
        await expect(message(page,"Second browser message")).toHaveClass(/chat-grouped/);
        await expect(message(receiver,"Second browser message")).toBeVisible();
        await message(page,"First browser message").hover();
        await message(page,"First browser message").getByRole("button",{name:"Редактировать"}).click();
        await page.getByRole("textbox",{name:"Сообщение",exact:true}).fill("Edited browser message");
        await page.getByRole("button",{name:"Сохранить сообщение"}).click();
        await expect(message(page,"Edited browser message").getByRole("img", { name: "Изменено" })).toBeVisible();
        await expect(message(receiver,"Edited browser message")).toBeVisible();

        const gif=Buffer.from("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7","base64");
        await page.getByRole("button",{name:"Добавить вложение"}).click();
        await page.locator('input[type="file"][accept*="image/gif"]').setInputFiles({name:"animation.gif",mimeType:"image/gif",buffer:gif});
        await expect(page.locator(".draft-photo")).toBeVisible();
        const uploaded=page.waitForResponse(r=>r.request().method()==="POST"&&/\/api\/chats\/[^/]+\/files$/.test(r.url()));
        await page.getByRole("button",{name:"Отправить",exact:true}).click();
        const result=await uploaded;
        expect(result.ok()).toBeTruthy();
        const file=await result.json();
        expect(file.name).toBe("animation.gif");
        expect(file.contentType).toBe("image/gif");
        expect(file.size).toBe(gif.length);
        await expect(receiver.locator('.chat-message img[alt="animation.gif"]')).toBeVisible();

        await page.getByRole("button",{name:"Записать голосовое"}).click();
        await expect(page.locator(".chat-recording")).toContainText("0:01");
        await page.getByRole("button",{name:"Отправить голосовое"}).click();
        const voice=receiver.locator(".chat-voice");
        await expect(voice.locator("svg .voice-wave-unplayed")).toBeVisible();
        await expect(voice.getByRole("button",{name:"Воспроизвести голосовое"})).toBeEnabled();
        await voice.getByRole("button",{name:/Скорость воспроизведения/}).click();
        await expect(voice.locator(".voice-rate")).toHaveText("1.5×");
        await voice.getByRole("button",{name:"Воспроизвести голосовое"}).click();
        await expect.poll(()=>voice.locator("audio").evaluate(a=>a.currentTime),{timeout:10000}).toBeGreaterThan(0);
        const played=voice.locator("svg .voice-wave-played");
        const unplayed=voice.locator("svg .voice-wave-unplayed");
        await expect(played).not.toHaveAttribute("d","");
        await voice.locator("audio").evaluate(a=>a.pause());
        const position=voice.getByRole("slider",{name:"Позиция в голосовом сообщении"});
        const seek=async fraction=>{
            await position.evaluate((input,part)=>{
                input.value=String(Number(input.max)*part);
                input.dispatchEvent(new Event("input",{bubbles:true}));
            },fraction);
        };
        await seek(.5);
        await expect(played).not.toHaveAttribute("d","");
        await expect(unplayed).not.toHaveAttribute("d","");
        const paints=await voice.locator(".chat-wave > svg").evaluate(svg=>{
            const played=svg.querySelector(".voice-wave-played"), unplayed=svg.querySelector(".voice-wave-unplayed");
            return {
                played:getComputedStyle(played).stroke,
                unplayed:getComputedStyle(unplayed).stroke,
                width:parseFloat(getComputedStyle(played).strokeWidth),
                opacity:Number(getComputedStyle(played).opacity),
                clipped:getComputedStyle(played).clipPath
            };
        });
        expect(paints.played).not.toBe("none");
        expect(paints.played).not.toBe(paints.unplayed);
        expect(paints.width).toBeGreaterThan(0);
        expect(paints.opacity).toBe(1);
        expect(paints.clipped).toBe("none");
        await seek(0);
        await expect(played).toHaveAttribute("d","");
        await voice.locator("audio").evaluate(a=>{a.currentTime=a.duration;});
        await expect(unplayed).toHaveAttribute("d","");
        await seek(.25);
        await expect(played).not.toHaveAttribute("d","");
        await expect(unplayed).not.toHaveAttribute("d","");
        expect(errors).toEqual([]);
    }finally{await other.close();}
});
