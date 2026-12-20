import {test, expect} from "@playwright/test";
test("storage cards, priority persistence, and S3 editor",async({page})=>{
    const errors=[];
    page.on("pageerror",e=>errors.push(e.message));
    await page.goto("/login");
    await page.locator("#login").fill("browseradmin");
    await page.locator("#password").fill("browser admin password");
    const button=name=>page.getByRole("button",{name,exact:true});
    await button("Войти").click();
    await button("Панель администратора").click();
    await button("Хранилище").click();
    await button("Изменить Локальный диск").click();
    await page.getByRole("slider").fill("3");
    await button("Сохранить").click();
    await expect(page.locator(".store-card")).toContainText("Приоритет 3");
    await page.route("**/api/admin/storage/stores",route=>route.fulfill({json:{
        localPriority:3,managed:true,stores:[{id:"sample",name:"Архив",priority:2,bucket:"demo",
            endpoint:"https://example.invalid",prefix:"qsock",region:"us-east-1",usedBytes:5500000000,limitBytes:10000000000}]
    }}));
    await button("Обновить").click();
    await expect(page.getByText("55%",{exact:true}).last()).toBeVisible();
    await button("Изменить Архив").click();
    await expect(page.getByLabel("Бакет")).toHaveValue("demo");
    await expect(page.getByRole("slider")).toHaveValue("2");
    await page.keyboard.press("Escape");
    page.once("dialog",dialog=>dialog.dismiss());
    await button("Удалить Архив").click();
    await expect(page.locator(".store-card")).toHaveCount(2);
    await page.setViewportSize({width:360,height:720});
    await button("Хранилище").click();
    await button("Добавить хранилище").click();
    const modal=page.getByRole("dialog");
    await expect(modal.getByRole("slider")).toHaveValue("1");
    await expect(modal.getByLabel("Бакет")).toBeVisible();
    expect(await modal.evaluate(el=>el.scrollWidth<=el.clientWidth)).toBe(true);
    await page.keyboard.press("Escape");
    await expect(modal).toBeHidden();
    expect(errors).toEqual([]);
});
