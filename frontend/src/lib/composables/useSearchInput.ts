import { useDebounceFn, useEventListener } from '@vueuse/core';
import { computed, onScopeDispose, shallowRef, watch } from 'vue';
import { onBeforeRouteLeave } from 'vue-router';

export function useSearchInput(read: () => string, write: (value: string) => void) {
	const value = shallowRef(read());
	const commit = useDebounceFn(() => {
		write(value.value);
	}, 300);

	function cancel() {
		commit.cancel();
	}

	onScopeDispose(cancel);
	useEventListener(window, 'popstate', cancel);
	onBeforeRouteLeave(() => {
		cancel();
	});

	watch(read, (next) => {
		if (!commit.isPending.value && next !== value.value.trim()) {
			value.value = next;
		}
	});

	const search = computed({
		get: () => value.value,
		set(next: string) {
			value.value = next;
			if (next) void commit();
			else {
				cancel();
				write('');
			}
		}
	});

	function reset() {
		cancel();
		value.value = '';
	}

	return { search, reset, cancel };
}
