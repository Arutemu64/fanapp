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
const backend = { manager: "pep621", packageFile: "backend/pyproject.toml", datasource: "pypi" };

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
	[backend, "project.dependencies", "fastapi", "patch", false, "7 days", "0.165.0"],
	[backend, "project.dependencies", "pydantic", "patch", true, "7 days"],
	[backend, "project.dependencies", "procrastinate", "patch", false],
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
