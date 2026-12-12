import {test,expect} from "@playwright/test";

const login=async(page,user,password)=>{
    await page.goto("/login");
    await page.locator("#login").fill(user);
    await page.locator("#password").fill(password);
    await page.getByRole("button",{name:"Войти",exact:true}).click();
    await expect(page).toHaveURL(/\/chats(?:\?|$)/);
    await expect(page.locator(".chat-workspace")).toBeVisible();
};

test("published client supports admin settings, one-use invitation and mobile workspace",async({page,browser})=>{
    const errors=[];
    page.on("pageerror",error=>errors.push(error.message));
    await login(page,"browseradmin","browser admin password");
    await page.goto("/admin");
    await expect(page.getByRole("heading",{name:"Обзор сервера"})).toBeVisible();
    await page.getByRole("button",{name:"Настройки",exact:true}).click();
    await page.getByLabel("Режим регистрации").selectOption("2");
    await page.getByRole("button",{name:"Сохранить",exact:true}).click();
    await expect(page.getByText("Настройки сохранены.",{exact:true})).toBeVisible();
    await page.getByRole("button",{name:"Приглашения",exact:true}).click();
    await page.getByPlaceholder("Например, для друзей").fill("Browser test");
    await page.getByRole("button",{name:"Создать приглашение",exact:true}).click();
    const link=page.getByRole("textbox",{name:"Ссылка",exact:true});
    await expect(link).toBeVisible();
    const url=await link.inputValue();
    expect(url).toMatch(/#invite=[a-f0-9]{48}$/);
    const member=await browser.newContext({ignoreHTTPSErrors:true,viewport:{width:390,height:844}});
    try{
        const phone=await member.newPage();
        phone.on("pageerror",error=>errors.push(error.message));
        await phone.goto(url);
        await expect(phone.getByRole("heading",{name:"Регистрация"})).toBeVisible();
        await expect(phone.locator("#invite-code")).not.toHaveValue("");
        expect(new URL(phone.url()).hash).toBe("");
        await phone.locator("#login").fill("browsermember");
        await phone.locator("#password").fill("browser member password");
        await phone.locator("#confirm-password").fill("browser member password");
        await phone.getByRole("button",{name:"Зарегистрироваться",exact:true}).click();
        await expect(phone).toHaveURL(/\/chats(?:\?|$)/);
        await expect(phone.locator(".chat-workspace")).toBeVisible();
        expect(await phone.evaluate(()=>document.documentElement.scrollWidth)).toBeLessThanOrEqual(391);
        await phone.goto("/admin");
        await expect(phone.getByText("Доступ разрешён только администратору.",{exact:true})).toBeVisible();
    }finally{await member.close();}
    await page.getByRole("button",{name:"Обновить",exact:true}).click();
    await expect(page.getByRole("row",{name:/Browser test/})).toContainText("Исчерпано");
    await page.getByRole("button",{name:"Плагины",exact:true}).click();
    await expect(page.getByRole("heading",{name:"Плагины",exact:true})).toBeVisible();
    await expect(page.getByText("server-info",{exact:true})).toBeVisible();
    await page.getByRole("button",{name:"Звонки",exact:true}).click();
    await expect(page.getByText("Нет звонков.",{exact:true})).toBeVisible();
    await page.getByRole("button",{name:"Хранилище",exact:true}).click();
    await expect(page.getByRole("heading",{name:"Хранилище",exact:true})).toBeVisible();
    expect(errors).toEqual([]);
});
