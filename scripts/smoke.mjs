import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { createRequire } from "node:module";

const require = createRequire(new URL("../frontend/package.json", import.meta.url));
const { chromium, expect } = require("@playwright/test");
const site = process.argv[2];
assert.equal(new URL(site).hostname, "127.0.0.1");
const password = readFileSync(0, "utf8");
const browser = await chromium.launch();
try {
	const page = await browser.newPage({
		baseURL: site,
		ignoreHTTPSErrors: true,
		serviceWorkers: "block",
	});
	await page.route("**/*", (route) =>
		new URL(route.request().url()).origin === site ? route.continue() : route.abort(),
	);
	const readiness = await page.request.get("/api/debug/ready");
	assert.deepEqual(await readiness.json(), { status: "ready" });
	const config = await page.request.get("/api/config");
	assert.equal(config.status(), 200);
	assert.equal((await config.json()).deployment.timezone, "Europe/Moscow");

	const asset = page.waitForResponse(
		(response) =>
			response.url().includes("/_app/immutable/") && response.request().resourceType() === "script",
	);
	const shell = await page.goto("/login?next=%2Fprofile%2Faccount");
	assert.equal(shell.status(), 200);
	assert.equal((await asset).status(), 200);
	await page.getByRole("button", { name: "Войти по почте" }).click();
	await page.getByLabel("Почта").fill("smoke@example.org");
	await page.getByRole("button", { name: "Войти с паролем" }).click();
	const field = page.getByLabel("Пароль", { exact: true });
	await field.fill(password);
	await field.press("Enter");
	await expect(page).toHaveURL(/\/profile\/account$/, { timeout: 15000 });
	assert.equal((await (await page.request.get("/api/me")).json()).email, "smoke@example.org");
} finally {
	await browser.close();
}
