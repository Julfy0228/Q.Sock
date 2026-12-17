import { test, expect } from "@playwright/test";

test("profile opens from both identity blocks and displays saved details and shared chats", async ({ page }) => {
    await page.goto("/login");
    await page.locator("#login").fill("browseradmin");
    await page.locator("#password").fill("browser admin password");
    await page.getByRole("button", { name: "Войти", exact: true }).click();
    const ownProfile = page.locator(".chat-profile-dock .chat-profile-trigger");
    await ownProfile.locator("b").click();

    const profile = page.locator(".profile-window");
    await profile.getByRole("button", { name: "Редактировать профиль" }).click();
    await profile.getByRole("textbox", { name: "Обо мне" }).fill("Профиль в Q.Sock 🐱");
    await profile.getByRole("button", { name: "Сохранить", exact: true }).click();
    await expect(profile.locator(".profile-about")).toHaveText("Профиль в Q.Sock 🐱");
    await profile.getByRole("button", { name: "Закрыть", exact: true }).click();

    const login = "profilepeer" + Date.now();
    const peer = await page.evaluate(async userName => {
        const { api } = await import("/js/chat/chat-api.js");
        return api("admin/users", {
            method: "POST",
            data: { userName, displayName: "Profile test peer", password: "browser peer password" }
        });
    }, login);
    expect(peer.id).toBeTruthy();
    await page.getByRole("button", { name: "Новый чат", exact: true }).click();
    await page.getByPlaceholder("Имя или @логин").fill("@" + login);
    await page.locator(".chat-user-results button").filter({ hasText: "Profile test peer" }).click();
    await page.locator(".chat-peer-title").getByRole("button", { name: "Профиль Profile test peer", exact: true }).click();

    await expect(profile.locator(".user-avatar").first()).toHaveCSS("width", "84px");
    await expect(profile.getByRole("heading", { name: "Дата регистрации" }).locator("..")).not.toContainText("Неизвестна");
    await profile.getByRole("button", { name: "Profile test peer" }).click();
    await expect(profile).toHaveCount(0);
    await expect(page.getByRole("textbox", { name: "Сообщение", exact: true })).toBeVisible();

    await page.route("https://raw.githubusercontent.com/Julfy0228/Q.Sock.Docs/main/docs/**", route => {
        const path = new URL(route.request().url()).pathname.split("/").at(-1);
        const body = path === "navigation.json"
            ? JSON.stringify({ home: "index.md", pages: [{ path: "index.md", title: "Начало" }, { path: "chat.md", title: "Разговоры" }] })
            : path === "chat.md" ? "# Как отправить сообщение\n\nОткройте чат." : "# Руководство";
        return route.fulfill({ body, headers: { "Access-Control-Allow-Origin": "*" } });
    });
    await page.setViewportSize({ width: 390, height: 844 });
    await page.getByRole("button", { name: "Назад к списку", exact: true }).click();
    await page.getByRole("button", { name: "Профиль", exact: true }).click();
    await page.getByRole("button", { name: "Справка", exact: true }).click();
    const help = page.locator(".help-workspace");
    await expect(help.getByRole("navigation", { name: "Статьи" })).toBeVisible();
    await expect(help.locator(".help-article")).not.toBeVisible();
    await help.getByRole("button", { name: "Разговоры", exact: true }).click();
    await expect(help.getByRole("heading", { name: "Как отправить сообщение" })).toBeVisible();
    await expect(help.getByRole("navigation", { name: "Статьи" })).not.toBeVisible();
    await help.getByRole("button", { name: "К списку статей" }).click();
    await expect(help.getByRole("navigation", { name: "Статьи" })).toBeVisible();
});
