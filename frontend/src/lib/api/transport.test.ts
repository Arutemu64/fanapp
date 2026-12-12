import { QueryClient } from '@tanstack/svelte-query';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { isReachable, markReachable } from '#lib/services/reachability.js';

import { client } from './generated/client.gen';
import { watchApiResponses } from './index';
import { gotNoApiAnswer, HttpFailure } from './transport';

function request(response: Response) {
	return client.get({
		baseUrl: 'https://api.test',
		url: '/me',
		fetch: () => Promise.resolve(response)
	});
}

describe('SDK HTTP failures', () => {
	beforeEach(() => watchApiResponses(new QueryClient(), vi.fn()));
	afterEach(() => markReachable(true));

	it.each([403, 413, 429, 500])(
		'keeps a permanent HTTP %i rejection out of offline retries',
		async (status) => {
			const { error } = await request(new Response('<html>Rejected</html>', { status }));
			expect(error).toBeInstanceOf(HttpFailure);
			expect(error).toMatchObject({ status });
			expect(gotNoApiAnswer(error)).toBe(false);
			expect(isReachable()).toBe(true);
		}
	);

	it.each([502, 503, 504])('retries an uncoded gateway %i', async (status) => {
		const { error } = await request(
			new Response(status === 502 ? '<html>Bad gateway</html>' : null, { status })
		);
		expect(gotNoApiAnswer(error)).toBe(true);
		expect(isReachable()).toBe(false);
	});

	it('keeps the API reachable when email delivery fails', async () => {
		markReachable(false);
		const problem = {
			code: 'EMAIL_DELIVERY_FAILED',
			status: 502,
			type: '/problems/email-delivery-failed',
			title: 'Bad Gateway'
		};
		const { error } = await request(
			Response.json(problem, {
				status: 502,
				headers: { 'content-type': 'application/problem+json' }
			})
		);
		expect(error).toEqual(problem);
		expect(gotNoApiAnswer(error)).toBe(false);
		expect(isReachable()).toBe(true);
	});
});
