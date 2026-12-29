import { QueryClient } from '@tanstack/svelte-query';
import { afterEach, expect, it, vi } from 'vitest';

import { m } from '#lib/paraglide/messages.js';

import { collectDiagnostics } from './collectDiagnostics.js';

afterEach(() => {
	vi.unstubAllGlobals();
});

it('collects a report without optional browser APIs and shows the latest cache entry per screen', async () => {
	vi.stubGlobal('navigator', { userAgent: 'test' });
	const queryClient = new QueryClient();
	queryClient.setQueryData([{ _id: 'getCurrentUser', variant: 1 }], {}, { updatedAt: 123 });
	queryClient.setQueryData([{ _id: 'getCurrentUser', variant: 2 }], {}, { updatedAt: 456 });
	queryClient.setQueryData([{ _id: 'other' }], {}, { updatedAt: 789 });
	const report = await collectDiagnostics({
		user: null,
		installed: false,
		version: '1',
		build: 'test',
		queryClient,
		signal: new AbortController().signal
	});
	expect(report).toMatchObject({
		account: null,
		serviceWorker: 'unsupported',
		push: { permission: 'unsupported', subscribed: false },
		storage: { usageBytes: null, quotaBytes: null, persisted: null },
		cache: [{ label: m.nav_profile(), updatedAt: 456 }]
	});
	queryClient.clear();
});
