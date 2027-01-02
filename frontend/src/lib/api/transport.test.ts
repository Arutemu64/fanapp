import { describe, expect, it, vi } from 'vitest';

import { client } from './generated/client.gen';
import './index';
import { gotNoApiAnswer, HttpFailure } from './transport';

function request(response: Response) {
	return client.get({
		baseUrl: 'https://api.test',
		url: '/me',
		fetch: () => Promise.resolve(response)
	});
}

describe('SDK HTTP failures', () => {
	it.each([403, 413, 429, 500])(
		'keeps a permanent HTTP %i rejection out of offline retries',
		async (status) => {
			const { error } = await request(new Response('<html>Rejected</html>', { status }));
			expect(error).toBeInstanceOf(HttpFailure);
			expect(error).toMatchObject({ status });
			expect(gotNoApiAnswer(error)).toBe(false);
		}
	);

	it.each([new TypeError('Failed to fetch'), new DOMException('Timed out', 'TimeoutError')])(
		'keeps a 413 rejection when its body read fails with %s',
		async (cause) => {
			const body = new ReadableStream({
				pull(controller) {
					controller.error(cause);
				}
			});
			const fetch = vi
				.fn<typeof globalThis.fetch>()
				.mockResolvedValue(new Response(body, { status: 413 }));
			vi.stubGlobal('fetch', fetch);

			const { error } = await client.get({ baseUrl: 'https://api.test', url: '/me' });
			expect(error).toBeInstanceOf(HttpFailure);
			expect(error).toMatchObject({ status: 413 });
			expect(gotNoApiAnswer(error)).toBe(false);
			expect(fetch).toHaveBeenCalledOnce();
		}
	);

	it.each([502, 503, 504])('retries an uncoded gateway %i', async (status) => {
		const { error } = await request(
			new Response(status === 502 ? '<html>Bad gateway</html>' : null, { status })
		);
		expect(gotNoApiAnswer(error)).toBe(true);
	});

	it('keeps the API reachable when email delivery fails', async () => {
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
	});
});
it.each(['GET', 'HEAD', 'OPTIONS', 'POST', 'PUT', 'PATCH', 'DELETE'] as const)(
	'sends the browser header only for writes (%s)',
	async (method) => {
		const fetch = vi.fn<typeof globalThis.fetch>().mockResolvedValue(new Response());
		vi.stubGlobal('fetch', fetch);
		await client.request({
			baseUrl: 'https://api.test',
			url: '/config',
			method,
			headers: { 'X-User-Header': 'kept' }
		});
		const call = fetch.mock.calls[0];
		if (!call) throw new Error('Expected fetch call');
		const [input, init] = call;
		const sent = new Request(input, init);
		expect(sent.credentials).toBe('include');
		expect(sent.headers.get('X-User-Header')).toBe('kept');
		expect(sent.headers.get('X-FanFan-Client')).toBe(
			['GET', 'HEAD', 'OPTIONS'].includes(method) ? null : 'web'
		);
	}
);
