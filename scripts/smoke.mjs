import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { createRequire } from "node:module";

const require = createRequire(new URL("../frontend/package.json", import.meta.url));
const { chromium, expect } = require("@playwright/test");
const site = process.argv[2];
assert.equal(new URL(site).hostname, "127.0.0.1");
const password = readFileSync(0, "utf8");
const proxyKey = process.argv[3];
assert.match(proxyKey, /^[A-Za-z0-9+/]{43}=$/);
const browser = await chromium.launch({
	args: ["--ignore-certificate-errors-spki-list=" + proxyKey],
});
try {
	const page = await browser.newPage({
		baseURL: site,
		ignoreHTTPSErrors: true,
		serviceWorkers: "allow",
	});
	await page.route("**/*", (route) =>
		new URL(route.request().url()).origin === site ? route.continue() : route.abort(),
	);
	const readiness = await page.request.get("/api/debug/ready");
	assert.deepEqual(await readiness.json(), { status: "ready" });
	const config = await page.request.get("/api/config");
	assert.equal(config.status(), 200);
	assert.equal((await config.json()).deployment.timezone, "Europe/Moscow");

	const schedule = await page.request.get("/schedule");
	assert.equal(schedule.status(), 200);
	assert.match(schedule.headers()["content-type"], /text\/html/);
	assert.equal(schedule.headers()["cache-control"], "no-cache");
	assert.equal(schedule.headers()["x-frame-options"], "DENY");
	const fallback = await page.request.get("/200.html");
	assert.equal(await schedule.text(), await fallback.text());
	assert.ok((await fallback.text()).includes('property="og:url" content="' + site + '/"'));
	assert.doesNotMatch(await fallback.text(), /__FANFAN_|fixture/);
	const data = await page.request.get("/api/schedule");
	assert.equal(data.status(), 200);
	assert.match(data.headers()["content-type"], /application\/json/);
	for (const url of ["/api/unknown", "/_app/immutable/missing.js", "/missing.css"]) {
		assert.equal((await page.request.get(url)).status(), 404);
	}
	const worker = await page.request.get("/service-worker.js");
	assert.match(worker.headers()["cache-control"], /no-store/);
	assert.match(worker.headers()["content-type"], /javascript/);
	assert.doesNotMatch(await worker.text(), /__FANFAN_SHELL__/);
	assert.equal((await page.request.get("/healthz")).status(), 200);

	const asset = page.waitForResponse(
		(response) =>
			response.url().includes("/_app/immutable/") && response.request().resourceType() === "script",
	);
	const shell = await page.goto("/login?next=%2Fprofile%2Faccount");
	assert.equal(shell.status(), 200);
	assert.equal((await asset).status(), 200);
	assert.match((await asset).headers()["cache-control"], /immutable/);
	const settings = JSON.parse(
		await page.locator('meta[name="fanapp-client"]').getAttribute("content"),
	);
	assert.equal(settings.siteUrl, site);
	assert.equal(settings.sentry.environment, "smoke");
	assert.equal(settings.sentry.tracesSampleRate, 0);
	await page.getByRole("button", { name: "Войти по почте" }).click();
	await page.getByLabel("Почта").fill("smoke@example.org");
	await page.getByRole("button", { name: "Войти с паролем" }).click();
	const field = page.getByLabel("Пароль", { exact: true });
	await field.fill(password);
	await field.press("Enter");
	await expect(page).toHaveURL(/\/profile\/account$/, { timeout: 15000 });
	assert.equal((await (await page.request.get("/api/me")).json()).email, "smoke@example.org");

	await page.waitForFunction(() => navigator.serviceWorker.controller !== null);
	await page.context().setOffline(true);
	await page.goto("/map");
	await expect(page.getByRole("heading", { name: "Карта", level: 1 })).toBeVisible();
} finally {
	await browser.close();
}
