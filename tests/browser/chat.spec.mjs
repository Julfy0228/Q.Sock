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
    await expect(page.getByRole("textbox",{name:"Сообщение",exact:true})).toBeFocused();
}

async function messageGeometry(row) {
    return row.evaluate(async element => {
        await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
        const nodes = [element, element.parentElement.nextElementSibling,
            ...element.querySelectorAll(".user-avatar, .user-avatar-status, .chat-byline, .chat-message-text, .chat-photo-album, .chat-attachments img")];
        return nodes.filter(Boolean).map(node => {
            const { x, y, width, height } = node.getBoundingClientRect();
            return [x, y, width, height];
        });
    });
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
    await expect(page).toHaveTitle("Чаты/Chat test peer");
    await page.locator(".chat-conversation-row").filter({ hasText: "Chat test peer" }).click({ button: "right" });
    await expect(page.getByRole("menuitem", { name: "Удалить чат" })).toBeVisible();
    await page.keyboard.press("Escape");
    await expect(page.getByRole("menuitem", { name: "Удалить чат" })).toHaveCount(0);
    await page.getByRole("button", { name: "Фильтры", exact: true }).click();
    await expect(page.getByRole("dialog", { name: "Фильтры поиска" })).toBeVisible();
    await page.keyboard.press("Escape");
    await expect(page.getByRole("dialog", { name: "Фильтры поиска" })).not.toBeVisible();
    await page.getByRole("button", { name: "Закрыть поиск сообщений" }).click();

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

        await receiver.evaluate(() => { document.documentElement.style.zoom = "1.25"; });
        const draft = receiver.getByRole("textbox", { name: "Сообщение", exact: true });
        await draft.fill("Черновик\nсо второй\nи третьей строкой");
        const first = message(receiver, "Edited browser message");
        const photo = receiver.locator('.chat-message').filter({ has: receiver.locator('img[alt="animation.gif"]') });
        await photo.locator("img").evaluate(image => image.decode());
        await receiver.mouse.move(2, 2);
        const original = await messageGeometry(first);
        const originalPhoto = await messageGeometry(photo);
        await first.hover({ position: { x: 5, y: 8 } });
        await expect(first.getByRole("button", { name: "Ответить" })).toBeVisible();
        expect(await messageGeometry(first)).toEqual(original);
        expect(await messageGeometry(photo)).toEqual(originalPhoto);
        await first.click({ position: { x: 5, y: 8 } });
        await expect(first).toHaveClass(/message-selected/);
        expect(await messageGeometry(first)).toEqual(original);
        expect(await messageGeometry(photo)).toEqual(originalPhoto);
        await receiver.keyboard.press("Escape");
        await expect(draft).toHaveValue("Черновик\nсо второй\nи третьей строкой");
        await draft.clear();

        await page.getByRole("button", { name: "Новый чат", exact: true }).click();
        await expect(page.getByRole("dialog", { name: "Новый чат" })).toBeVisible();
        await page.evaluate(() => document.activeElement.blur());
        await page.keyboard.press("Escape");
        await expect(page.getByRole("dialog", { name: "Новый чат" })).toHaveCount(0);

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
        const originalSource = await voice.locator("audio").evaluate(audio => {
            const source = audio.src;
            Object.defineProperty(audio, "error", {
                configurable: true, value: { code: 2, message: "Simulated blob read failure" }
            });
            audio.dispatchEvent(new Event("error"));
            delete audio.error;
            return source;
        });
        await expect.poll(() => voice.locator("audio").evaluate(audio => audio.src))
            .not.toBe(originalSource);
        await expect.poll(() => voice.locator("audio").evaluate(audio => audio.readyState))
            .toBeGreaterThanOrEqual(2);
        expect(await voice.locator("audio").evaluate(async audio => {
            const response = await fetch(audio.src);
            return response.headers.get("Content-Type");
        })).toBe("audio/wav");
        await expect.poll(() => voice.locator("audio").evaluate(audio => audio.playbackRate)).toBe(1.5);
        await voice.locator("audio").evaluate(audio => audio.pause());
        await seek(0);
        await voice.getByRole("button", { name: "Воспроизвести голосовое" }).click();
        await expect.poll(() => voice.locator("audio").evaluate(audio => audio.currentTime))
            .toBeGreaterThan(0);
        expect(errors).toEqual([]);
    }finally{await other.close();}
});
