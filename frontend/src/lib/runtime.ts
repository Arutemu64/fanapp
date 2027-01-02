import type { App } from 'vue';

import { startAnalytics, type UmamiConfig } from './services/analytics';
import { readStorage, writeStorage } from './utils/safeStorage';

interface ClientSettings {
	siteUrl: string;
	sentry: { dsn: string; environment: string; tracesSampleRate: number };
	umami: Omit<UmamiConfig, 'siteUrl'>;
}

export function readSettings(content?: string): ClientSettings | undefined {
	// Vite leaves the deployment placeholder intact in development and preview.
	if (!content?.startsWith('{')) return;
	return JSON.parse(content) as ClientSettings;
}

const sensitiveHeaders = ['cookie', 'authorization', 'x-api-key', 'x-auth-token'];
const chunkErrorPattern =
	/dynamically imported module|Importing a module script failed|Unable to preload CSS/i;
const reloadStorageKey = 'fanfan-vue:reload';
const reloadCooldownMs = 30_000;

export function isChunkLoadError(error: unknown): boolean {
	const message =
		typeof error === 'object' && error !== null && 'message' in error ? error.message : error;
	return typeof message === 'string' && chunkErrorPattern.test(message);
}

export function canReloadForChunk(now = Date.now()): boolean {
	if (typeof navigator !== 'undefined' && !navigator.onLine) return false;
	const last = Number(readStorage('session', reloadStorageKey)) || 0;
	if (now - last <= reloadCooldownMs) return false;
	return writeStorage('session', reloadStorageKey, String(now));
}

function isServerHttpError(error: unknown): boolean {
	if (typeof error !== 'object' || error === null || !('status' in error)) return false;
	return typeof error.status === 'number' && error.status >= 500;
}

export async function startTelemetry(app: App, settings: ClientSettings) {
	startAnalytics({ ...settings.umami, siteUrl: settings.siteUrl });
	if (!settings.sentry.dsn) return;
	const { init, captureException } = await import('@sentry/vue');
	init({
		app,
		...settings.sentry,
		beforeSend(event, hint) {
			if (isServerHttpError(hint.originalException) || isChunkLoadError(hint.originalException))
				return null;
			const request = event.request;
			if (request) {
				delete request.cookies;
				for (const name of Object.keys(request.headers ?? {})) {
					if (request.headers && sensitiveHeaders.includes(name.toLowerCase()))
						request.headers[name] = '[Filtered]';
				}
			}
			return event;
		}
	});
	return captureException;
}
