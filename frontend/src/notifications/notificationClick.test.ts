import { expect, it, vi } from 'vitest';

import { openNotification } from '../../worker/notificationClick';
const origin = 'https://festival.example';
const path = '/schedule?q=42';
it('focuses an exact match without replacing its page', async () => {
	const app = { url: origin + path, focus: vi.fn(), navigate: vi.fn() };
	const open = vi.fn();
	await openNotification(path, origin, [app], open);
	expect(app.focus).toHaveBeenCalledOnce();
	expect(app.navigate).not.toHaveBeenCalled();
	expect(open).not.toHaveBeenCalled();
});
it('navigates the open app to the notification including the search', async () => {
	const app = { url: origin + '/', focus: vi.fn(), navigate: vi.fn().mockResolvedValue(null) };
	await openNotification(path, origin, [app], vi.fn());
	expect(app.navigate).toHaveBeenCalledWith(origin + path);
});
it.each(['https://outside.example', '//other.example', 'https://[', 'javascript:alert(1)', null])(
	'falls back to Home for %s',
	async (raw) => {
		const open = vi.fn();
		await openNotification(raw, origin, [], open);
		expect(open).toHaveBeenCalledWith(origin + '/');
	}
);
