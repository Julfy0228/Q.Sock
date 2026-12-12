import {test,expect} from "@playwright/test";
import {login,adminPlugins,request,fixtureId} from "./plugin-helpers.mjs";

test("external plugin applies protected overrides after server restart",async({page})=>{
    test.skip(process.env.QSOCK_BROWSER_PLUGIN_RESTART!=="1","Run after the primary browser suite");
    await login(page,"browseradmin","browser admin password");
    const row=await adminPlugins(page);
    await expect(row).toContainText("Загружен");
    await expect(row).not.toContainText("Нужен перезапуск");
    const list=await request(page,"admin/plugins");
    const plugin=list.body.items.find(p=>p.id===fixtureId);
    expect(plugin.restartRequired).toBe(false);
    expect(plugin.fields.find(f=>f.key==="Limit").value).toBe("7");
    expect(plugin.fields.find(f=>f.key==="Token")).toMatchObject({value:null,hasValue:true});
    expect(JSON.stringify(list.body)).not.toContain("browser-fixture-override-secret");
    await page.getByRole("button",{name:"Fixture overview",exact:true}).click();
    await expect(page.getByText("Startup limit: 7",{exact:true})).toBeVisible();
    const result=await request(page,"admin/plugins/"+fixtureId,"PUT",{enabled:false,values:{Token:null,Limit:null,Mode:null,Flag:null}});
    expect(result.status).toBe(200);
    expect(result.body.restartRequired).toBe(true);
    expect(result.body.enabled).toBe(false);
    expect(result.body.fields.find(f=>f.key==="Limit").value).toBe("5");
    expect((await request(page,"modules/"+fixtureId+"/overview")).status).toBe(200);
});

test("disabled external plugin is absent from routes after restart",async({page})=>{
    test.skip(process.env.QSOCK_BROWSER_PLUGIN_RESTART!=="2","Run after disabling the fixture");
    await login(page,"browseradmin","browser admin password");
    const row=await adminPlugins(page);
    await expect(row).toContainText("Отключён");
    await expect(row).not.toContainText("Нужен перезапуск");
    const list=await request(page,"admin/plugins");
    const plugin=list.body.items.find(p=>p.id===fixtureId);
    expect(plugin.enabled).toBe(false);
    expect(plugin.restartRequired).toBe(false);
    expect(plugin.fields.find(f=>f.key==="Limit").value).toBe("5");
    expect(plugin.fields.find(f=>f.key==="Mode").value).toBe("basic");
    expect(plugin.fields.find(f=>f.key==="Flag").value).toBe("false");
    expect(plugin.fields.find(f=>f.key==="Token")).toMatchObject({value:null,hasValue:true});
    const catalog=await request(page,"modules");
    expect(catalog.body.some(m=>m.id===fixtureId)).toBe(false);
    expect((await request(page,"modules/"+fixtureId+"/overview")).status).toBe(404);
    await expect(page.getByRole("button",{name:"Fixture overview",exact:true})).toHaveCount(0);
});
