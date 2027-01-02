import { guestApi } from './api';
import { expect, test } from './browser';
import { config } from './data';

test('live configuration changes apply only after a valid handshake, including repeated signals', async ({
	page
}) => {
	await guestApi(page);
	await page.clock.setFixedTime(new Date('2027-03-01T00:00:00Z'));
	let date = '01';
	await page.route('**/api/config', (route) =>
		route.fulfill({
			json: {
				...config,
				festivalStartsAt: '2027-04-' + date + 'T04:00:00Z',
				festivalEndsAt: '2027-04-' + date + 'T14:00:00Z'
			}
		})
	);
	await page.addInitScript(() => {
		class Stream extends EventTarget {
			constructor() {
				super();
				Object.assign(window, { stream: this });
			}
			close() {}
		}
		Object.defineProperty(window, 'EventSource', { value: Stream });
	});
	const send = (type: string, data: object) =>
		page.evaluate(
			([name, body]) => {
				const stream = (window as unknown as { stream: EventTarget }).stream;
				stream.dispatchEvent(new MessageEvent(name, { data: JSON.stringify(body) }));
			},
			[type, data] as const
		);
	await page.goto('/');
	await expect(page.getByText('1 апреля 2027, четверг')).toBeVisible();
	await send('connection_established', { authenticated: false });
	await send('config_updated', {});
	date = '02';
	await send('connection_established', {
		authenticated: false,
		serverTime: '2027-03-01T00:00:00Z',
		connectionId: 'test'
	});
	await send('config_updated', {});
	await expect(page.getByText('2 апреля 2027, пятница')).toBeVisible();
	date = '03';
	await send('config_updated', {});
	await expect(page.getByText('3 апреля 2027, суббота')).toBeVisible();
});
