import {test,expect} from "@playwright/test";
import {login,adminPlugins,request,fixtureId} from "./plugin-helpers.mjs";

test("external plugin metadata, configuration, secret masking and authorization",async({page,browser})=>{
    test.skip(!process.env.QSOCK_BROWSER_PLUGINS,"Requires external browser fixture");
    const errors=[];
    page.on("pageerror",error=>errors.push(error.message));
    await login(page,"browseradmin","browser admin password");
    const row=await adminPlugins(page);
    await expect(row).toContainText("1.0.0");
    await expect(row).toContainText("CI fixture");
    await expect(row).toContainText("Загружен");
    const catalog=await request(page,"modules");
    expect(catalog.status).toBe(200);
    expect(catalog.body.some(m=>m.id===fixtureId)).toBe(true);
    await page.getByRole("button",{name:"Fixture overview",exact:true}).click();
    await expect(page.getByText("Startup limit: 5",{exact:true})).toBeVisible();
    await row.getByRole("button",{name:"Открыть",exact:true}).click();
    const form=page.locator("form").filter({hasText:"External browser test plugin"});
    const secret=form.getByLabel("Fixture token",{exact:true});
    const limit=form.getByLabel("Fixture limit",{exact:true});
    await expect(secret).toHaveAttribute("type","password");
    await expect(secret).toHaveValue("");
    await expect(secret).toHaveAttribute("placeholder","Сохранён; пустое поле не изменяет значение");
    await expect(limit).toHaveValue("5");

    expect((await request(page,"admin/plugins/"+fixtureId,"PUT",{values:{Limit:"999"}})).status).toBe(400);
    expect((await request(page,"admin/plugins/"+fixtureId,"PUT",{values:{Unknown:"value"}})).status).toBe(400);
    await limit.fill("7");
    await secret.fill("browser-fixture-override-secret");
    await form.getByLabel("Fixture mode",{exact:true}).selectOption("advanced");
    await form.getByLabel("Fixture flag",{exact:true}).selectOption("true");
    await form.getByRole("button",{name:"Сохранить",exact:true}).click();
    await expect(page.getByText("Настройки сохранены. Перезапустите сервер для применения.",{exact:true})).toBeVisible();
    await expect(row).toContainText("Нужен перезапуск");
    await expect(secret).toHaveValue("");
    const list=await request(page,"admin/plugins");
    expect(list.status).toBe(200);
    const plugin=list.body.items.find(p=>p.id===fixtureId);
    expect(plugin.restartRequired).toBe(true);
    expect(plugin.fields.find(f=>f.key==="Token")).toMatchObject({value:null,hasValue:true});
    expect(JSON.stringify(list.body)).not.toContain("browser-fixture-override-secret");
    expect(JSON.stringify(list.body)).not.toContain("browser-fixture-baseline-secret");
    expect(plugin.fields.find(f=>f.key==="Limit").value).toBe("7");
    expect(plugin.fields.find(f=>f.key==="Mode").value).toBe("advanced");
    expect(plugin.fields.find(f=>f.key==="Flag").value).toBe("true");
    // Reloading the administration page must not apply restart-only settings.
    await page.reload();
    const reloaded=await adminPlugins(page);
    await reloaded.getByRole("button",{name:"Открыть",exact:true}).click();
    await expect(limit).toHaveValue("7");
    await expect(secret).toHaveValue("");
    expect((await request(page,"modules/"+fixtureId+"/overview")).body[0].description).toBe("Startup limit: 5");

    const peer=await request(page,"admin/users","POST",{userName:"pluginpeer",displayName:"Plugin test peer",password:"browser plugin peer password"});
    expect(peer.status).toBeLessThan(300);
    const other=await browser.newContext({baseURL:"https://localhost:7443",ignoreHTTPSErrors:true});
    try{
        const member=await other.newPage();
        member.on("pageerror",error=>errors.push(error.message));
        await login(member,"pluginpeer","browser plugin peer password");
        const visible=await request(member,"modules");
        expect(visible.status).toBe(200);
        expect(visible.body.some(m=>m.id===fixtureId)).toBe(false);
        expect((await request(member,"modules/"+fixtureId+"/overview")).status).toBe(403);
        expect((await request(member,"admin/plugins")).status).toBe(403);
        expect((await request(member,"admin/plugins/"+fixtureId,"PUT",{enabled:false})).status).toBe(403);
    }finally{await other.close();}
    expect(errors).toEqual([]);
});
