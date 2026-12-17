import {test,expect} from "@playwright/test";
import {login,request} from "./plugin-helpers.mjs";

const button=(page,name)=>page.getByRole("button",{name,exact:true});
const row=(page,text)=>page.getByRole("row").filter({hasText:text});

test("admin manages accounts, sessions, space roles and audit",async({page,browser})=>{
    test.setTimeout(120000);
    const errors=[];
    page.on("pageerror",error=>errors.push(error.message));
    page.on("dialog",dialog=>dialog.accept());
    await login(page,"browseradmin","browser admin password");
    await page.goto("/admin");
    await button(page,"Пользователи").click();
    await button(page,"Создать аккаунт").click();
    const editor=page.getByRole("dialog",{name:"Новый аккаунт"});
    await expect(editor).toBeVisible();
    await editor.getByLabel("Логин",{exact:true}).fill("adminmanaged");
    await editor.getByLabel("Имя",{exact:true}).fill("Browser managed account");
    await editor.getByLabel("Пароль",{exact:true}).fill("browser managed password");
    await editor.getByRole("button",{name:"Создать",exact:true}).click();
    await expect(page.getByText("Профиль сохранён.",{exact:true})).toBeVisible();
    await page.getByRole("searchbox",{name:"Поиск пользователей"}).fill("adminmanaged");
    await button(page,"Найти").click();
    const userRow=row(page,"@adminmanaged");
    await expect(userRow).toContainText("Пользователь");
    await userRow.getByRole("button",{name:"Изменить"}).click();
    const profileEditor=page.locator("dialog.admin-editor[open]");
    await expect(profileEditor).toHaveAccessibleName("Browser managed account");
    await profileEditor.getByLabel("Имя",{exact:true}).fill("Managed account updated");
    await profileEditor.getByRole("button",{name:"Сохранить профиль"}).click();
    await expect(userRow).toContainText("Managed account updated");
    const users=(await request(page,"admin/users?search=adminmanaged")).body.items;
    expect(users).toHaveLength(1);
    const userId=users[0].id;
    const me=(await request(page,"me")).body;
    expect((await request(page,"admin/users/"+me.id+"/access","PUT",{role:0,isSuspended:false})).status).toBe(409);

    const other=await browser.newContext({baseURL:"https://localhost:7443",ignoreHTTPSErrors:true});
    try{
        const peer=await other.newPage();
        peer.on("pageerror",error=>errors.push(error.message));
        await login(peer,"adminmanaged","browser managed password");
        expect((await request(peer,"admin/users")).status).toBe(403);
        const oldToken=await peer.evaluate(async()=>{
            const {token}=await import("/js/chat/chat-api.js");
            return token();
        });
        await profileEditor.getByLabel("Новый пароль",{exact:true}).fill("browser changed password");
        await profileEditor.getByRole("button",{name:"Сбросить пароль",exact:true}).click();
        await expect(page.getByText("Пароль изменён.",{exact:true})).toBeVisible();
        await expect(profileEditor.getByLabel("Новый пароль",{exact:true})).toHaveValue("");
        const revoked=await other.request.get("/api/me",{headers:{Authorization:"Bearer "+oldToken}});
        expect(revoked.status()).toBe(401);
        await peer.reload();
        await expect(peer).toHaveURL(/\/login(?:\?|$)/,{timeout:15000});
        await login(peer,"adminmanaged","browser changed password");
        const currentToken=await peer.evaluate(async()=>{
            const {token}=await import("/js/chat/chat-api.js");
            return token();
        });
        await profileEditor.getByRole("checkbox",{name:"Заблокировать аккаунт"}).check();
        await profileEditor.getByRole("button",{name:"Сохранить права",exact:true}).click();
        await expect(userRow).toContainText("Заблокирован");
        const blocked=await other.request.get("/api/me",{headers:{Authorization:"Bearer "+currentToken}});
        expect(blocked.status()).toBe(401);
        await profileEditor.getByRole("checkbox",{name:"Заблокировать аккаунт"}).uncheck();
        await profileEditor.getByRole("button",{name:"Сохранить права",exact:true}).click();
        await expect(userRow).toContainText("Активен");
    }finally{await other.close();}

    await profileEditor.getByRole("button",{name:"Закрыть",exact:true}).click();
    const discarded=await request(page,"admin/users","POST",{
        userName:"unusedaccount",displayName:"Unused account",password:"Unused test password"
    });
    expect(discarded.status).toBe(201);
    await page.getByRole("searchbox",{name:"Поиск пользователей"}).fill("unusedaccount");
    await button(page,"Найти").click();
    await row(page,"@unusedaccount").getByRole("button",{name:"Изменить"}).click();
    await profileEditor.getByRole("button",{name:"Удалить аккаунт",exact:true}).click();
    await profileEditor.getByRole("button",{name:"Удалить",exact:true}).click();
    await expect(profileEditor).toHaveCount(0);
    await expect(page.getByText("Аккаунт удалён.",{exact:true})).toBeVisible();
    expect((await request(page,"admin/users?search=unusedaccount")).body.items).toHaveLength(0);

    const privateChat = await request(page,"chats","POST",{type:"direct",name:"",userIds:[userId]});
    expect(privateChat.status).toBeLessThan(300);
    await page.getByRole("navigation",{name:"Разделы администрирования"}).getByRole("button",{name:"Чаты",exact:true}).click();
    const privateChatRow = row(page,"adminmanaged");
    await expect(privateChatRow).toContainText("Личный");
    await privateChatRow.getByRole("button",{name:"Удалить чат",exact:true}).click();
    const deleteChat = page.getByRole("dialog",{name:"Удалить чат",exact:true});
    await expect(deleteChat).toBeVisible();
    await deleteChat.getByRole("button",{name:"Удалить чат",exact:true}).click();
    await expect(privateChatRow).toHaveCount(0);
    expect((await request(page,"admin/chats?search=adminmanaged")).body.items).toHaveLength(0);

    const space=await request(page,"spaces","POST",{name:"Browser admin space"});
    expect(space.status).toBeLessThan(300);
    expect(space.body.id).toBeTruthy();
    const spaceId=space.body.id;
    await button(page,"Пространства").click();
    await row(page,"Browser admin space").getByRole("button",{name:"Открыть"}).click();
    await page.getByPlaceholder("Найти пользователя по имени или логину").fill("adminmanaged");
    await button(page,"Найти").click();
    const addForm=page.locator("form").filter({has:button(page,"Добавить")});
    await addForm.getByRole("combobox").first().selectOption(userId);
    await addForm.getByRole("button",{name:"Добавить",exact:true}).click();
    const memberRow=row(page,"@adminmanaged");
    await expect(memberRow).toBeVisible();
    await button(page,"Создать роль").click();
    const roleEditor=page.locator("form").filter({has:page.getByRole("heading",{name:"Редактор роли"})});
    await roleEditor.getByLabel("Название",{exact:true}).fill("Browser role");
    await roleEditor.getByLabel("Цвет (необязательно)",{exact:true}).fill("#5865f2");
    await roleEditor.getByLabel("Приоритет",{exact:true}).fill("10");
    await roleEditor.getByRole("checkbox",{name:"Отдельная группа участников"}).check();
    await roleEditor.getByRole("button",{name:"Сохранить",exact:true}).click();
    await expect(row(page,"Browser role").filter({hasText:"Обычная роль"})).toBeVisible();
    await memberRow.getByRole("checkbox",{name:"Browser role",exact:true}).check();
    await expect(page.getByText("Изменения сохранены.",{exact:true})).toBeVisible();
    const detail=(await request(page,"admin/spaces/"+spaceId)).body;
    const role=detail.roles.find(item=>item.name==="Browser role");
    expect(role.position).toBe(10);
    expect(role.separateSection).toBe(true);
    expect(detail.members.find(item=>item.userId===userId).roleIds).toContain(role.id);
    // Transfer is destructive only inside the isolated test database.
    const transfer=page.locator("form").filter({has:button(page,"Передать владение")});
    await transfer.getByRole("combobox").selectOption(userId);
    await transfer.getByRole("button",{name:"Передать владение",exact:true}).click();
    await expect(memberRow).toContainText("Владелец");
    const after=(await request(page,"admin/spaces/"+spaceId)).body;
    expect(after.ownerId).toBe(userId);

    await button(page,"Хранилище").click();
    await button(page,"Проверить хранилище").click();
    await expect(page.getByText("Кандидаты на очистку",{exact:true})).toBeVisible();
    await expect(button(page,"Удалить до 100 бесхозных файлов")).toBeDisabled();
    await button(page,"Журнал действий").click();
    for(const action of ["Создан аккаунт","Изменён профиль аккаунта","Сброшен пароль","Изменены права аккаунта","Удалён аккаунт","Создана роль","Изменены роли участника","Передано владение пространством"]){
        await expect(page.getByRole("cell",{name:action,exact:true}).first()).toBeVisible();
    }
    expect(errors).toEqual([]);
});
