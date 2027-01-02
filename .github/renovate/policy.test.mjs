import assert from "node:assert/strict";
import { readFileSync, realpathSync } from "node:fs";
import { test } from "node:test";
import { pathToFileURL } from "node:url";

// Use the validator's own preset resolver and matcher. Check these internal
// imports when upgrading the validator in mise.toml.
const validator = pathToFileURL(realpathSync(process.argv[2]));
const load = (path) => import(new URL(path, validator));
const { init } = await load("logger/index.js");
await init();
const { resolveConfigPresets } = await load("config/presets/index.js");
const { getConfig } = await load("config/defaults.js");
const { mergeChildConfig } = await load("config/index.js");
const { applyPackageRules } = await load("util/package-rules/index.js");
const input = JSON.parse(readFileSync(".github/renovate.jsonc", "utf8"));
const { config } = await resolveConfigPresets(input);
const base = mergeChildConfig(getConfig(), config);

const workflow = {
	manager: "github-actions",
	packageFile: ".github/workflows/ci.yml",
	datasource: "github-tags",
};
const frontend = { manager: "npm", packageFile: "frontend/package.json", datasource: "npm" };

function policy(source, depType, depName, updateType, currentVersion = "1.2.3") {
	return applyPackageRules(
		{
			...base,
			...source,
			depType,
			depName,
			packageName: depName,
			updateType,
			currentVersion,
		},
		"policy-test",
	);
}

for (const [source, type, name, update, automerge, age, version] of [
	[workflow, "action", "actions/checkout", "patch", true, "14 days"],
	[workflow, "workflow", "example/ci", "minor", true, "14 days"],
	[workflow, "action", "actions/checkout", "digest", false, "14 days"],
	[workflow, "action", "actions/checkout", "pinDigest", false],
	[
		{ ...workflow, datasource: "docker" },
		"container",
		"mcr.microsoft.com/playwright",
		"minor",
		false,
	],
	[
		{ ...workflow, datasource: "docker" },
		"container",
		"mcr.microsoft.com/playwright",
		"digest",
		false,
	],
	[{ ...workflow, datasource: "github-runners" }, "github-runner", "ubuntu", "minor", false],
	[frontend, "devDependencies", "eslint", "minor", true, "14 days"],
	[frontend, "devDependencies", "new-tool", "minor", false],
	[frontend, "dependencies", "uuid", "patch", true, "14 days"],
]) {
	test(`${name} ${update} automerge=${automerge}`, async () => {
		const rule = await policy(source, type, name, update, version);
		assert.equal(rule.automerge, automerge);
		if (age) assert.equal(rule.minimumReleaseAge, age);
	});
}

test("PostgreSQL majors require dashboard approval", async () => {
	const compose = { manager: "docker-compose", datasource: "docker", packageFile: "compose.yaml" };
	const rule = await policy(compose, "service", "postgres", "major");
	assert.equal(rule.dependencyDashboardApproval, true);
	assert.equal(rule.automerge, false);
});

test("security fixes bypass the cooldown but require review", async () => {
	const patch = await policy(frontend, "dependencies", "uuid", "patch");
	const alert = mergeChildConfig(patch, patch.vulnerabilityAlerts);
	assert.equal(alert.automerge, false);
	assert.equal(alert.minimumReleaseAge, null);
	assert.deepEqual(alert.schedule, []);
});

test("daily updates and weekly reviewed lockfile maintenance", () => {
	assert.deepEqual(base.schedule, ["* 0-5 * * *"]);
	assert.equal(base.lockFileMaintenance.enabled, true);
	assert.deepEqual(base.lockFileMaintenance.schedule, ["* 0-5 * * 1"]);
	assert.equal(base.lockFileMaintenance.automerge, false);
});

test("Oxlint updates include the matching ESLint plugin", async () => {
	const linter = await policy(frontend, "devDependencies", "oxlint", "minor");
	const plugin = await policy(frontend, "devDependencies", "eslint-plugin-oxlint", "minor");
	assert.ok(linter.groupName);
	assert.equal(linter.groupName, plugin.groupName);
});

test("Vue updates keep paired packages together and majors under review", async () => {
	for (const [first, second] of [
		["@tanstack/vue-query", "@tanstack/query-persist-client-core"],
		["@sentry/vue", "@sentry/vite-plugin"],
	]) {
		const runtime = await policy(frontend, "dependencies", first, "patch");
		const type = second.startsWith("@sentry/") ? "devDependencies" : "dependencies";
		const peer = await policy(frontend, type, second, "patch");
		assert.ok(runtime.groupName);
		assert.equal(runtime.groupName, peer.groupName);
	}
	for (const name of ["vue", "vue-router", "pinia", "reka-ui"]) {
		const major = await policy(frontend, "dependencies", name, "major");
		assert.equal(major.automerge, false);
		assert.ok(major.addLabels.includes("major-review"));
	}
});
