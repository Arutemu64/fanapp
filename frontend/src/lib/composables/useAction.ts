import { onScopeDispose, shallowRef } from 'vue';

import { getApiErrorDetail } from '#lib/api/errors.js';

export function useAction() {
	const busy = shallowRef(false);
	const error = shallowRef('');
	const controller = new AbortController();
	onScopeDispose(() => controller.abort());
	async function run(action: (signal: AbortSignal) => Promise<void>, fallback: string) {
		if (busy.value) return;
		busy.value = true;
		error.value = '';
		try {
			await action(controller.signal);
		} catch (reason) {
			error.value = getApiErrorDetail(reason) ?? fallback;
		} finally {
			busy.value = false;
		}
	}
	return { busy, error, run };
}
