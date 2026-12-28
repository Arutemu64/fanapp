import type { PrecacheEntry } from 'workbox-precaching';

const SHELL_FILE = /\.(js|css|html|svg|ico|webmanifest|woff2|json|wasm)$/;

const ICON = /^icons\/[^/]+\.png$/;

const UNUSED_FONT_SUBSET = /-(greek|greek-ext|vietnamese)-[^/]*\.woff2$/;

interface BuildOutput {
	immutable: readonly { path: string }[];
	assets: readonly { path: string }[];
	fallbackPage: string;
	version: string;
}

export function buildPrecacheManifest(output: BuildOutput): PrecacheEntry[] {
	const entries: PrecacheEntry[] = [];

	for (const { path } of output.immutable) {
		if (SHELL_FILE.test(path) && !UNUSED_FONT_SUBSET.test(path)) {
			entries.push({ url: path, revision: null });
		}
	}

	for (const { path } of output.assets) {
		if (SHELL_FILE.test(path) || ICON.test(path)) {
			entries.push({ url: path, revision: output.version });
		}
	}

	// ASP.NET replaces the marker with a digest of the deployment-specific HTML.
	entries.push({ url: output.fallbackPage, revision: `${output.version}-__FANFAN_SHELL__` });

	return entries;
}

export function immutableImagePaths(immutable: BuildOutput['immutable']): Set<string> {
	return new Set(
		immutable
			.filter(({ path }) => /\.(avif|webp|png|jpe?g)$/.test(path))
			.map(({ path }) => `/${path}`)
	);
}
