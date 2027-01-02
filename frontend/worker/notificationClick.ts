function destination(raw: unknown, origin: string) {
	if (typeof raw === 'string' && URL.canParse(raw, origin)) {
		const url = new URL(raw, origin);
		if (url.origin === origin && url.protocol === new URL(origin).protocol) return url.href;
	}
	return origin + '/';
}
interface AppWindow {
	url: string;
	focus: () => Promise<unknown>;
	navigate: (url: string) => Promise<unknown>;
}
export async function openNotification(
	raw: unknown,
	origin: string,
	windows: readonly AppWindow[],
	open: (url: string) => Promise<unknown>
) {
	const target = destination(raw, origin);
	const exact = windows.find((client) => client.url === target);
	if (exact) {
		await exact.focus();
		return;
	}
	const existing = windows[0];
	if (!existing) {
		await open(target);
		return;
	}
	await existing.focus();
	await existing.navigate(target).catch(() => open(target));
}
