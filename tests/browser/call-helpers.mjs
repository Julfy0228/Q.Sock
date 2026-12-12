import { expect } from "@playwright/test";

export async function clickCallControl(stage, name) {
    // The toolbar ignores pointer clicks until movement over the stage wakes it.
    await stage.hover({ position: { x: 12, y: 12 } });
    await expect(stage).not.toHaveClass(/\bidle\b/);
    await stage.locator(".call-controls").getByRole("button", { name, exact: true }).click({ timeout: 5000 });
}
