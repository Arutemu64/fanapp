import { afterNavigate, beforeNavigate } from '$app/navigation';
import { page } from '$app/state';
import { useDebounce } from 'runed';
import { onDestroy, untrack } from 'svelte';

export function useSearchInput(read: () => string, write: (value: string) => void) {
	let value = $state(untrack(read));
	const commit = useDebounce(() => write(value), 300);

	function cancel() {
		if (commit.pending) commit.cancel();
	}

	onDestroy(cancel);
	beforeNavigate(({ to, type }) => {
		if (type === 'popstate' || to?.route.id !== page.route.id) cancel();
	});
	afterNavigate(() => {
		if (!commit.pending && read() !== value.trim()) value = read();
	});

	return {
		get value() {
			return value;
		},
		set value(next: string) {
			value = next;
		},
		input: () => {
			void commit().catch((error: unknown) => {
				if (error !== 'Cancelled') throw error;
			});
		},
		cancel,
		clear: () => {
			cancel();
			value = '';
			write('');
		}
	};
}
