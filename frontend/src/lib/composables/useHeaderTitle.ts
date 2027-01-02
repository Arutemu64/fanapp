import { createInjectionState } from '@vueuse/core';
import { onScopeDispose, shallowRef } from 'vue';

type TitleGetter = () => string | undefined;

const [provideHeaderTitle, injectHeaderTitle] = createInjectionState(() =>
	shallowRef<TitleGetter>()
);

export { provideHeaderTitle };

export function useHeaderTitle(getTitle: TitleGetter) {
	const current = injectHeaderTitle();
	if (!current) throw new Error('Missing header title provider');
	current.value = getTitle;
	onScopeDispose(() => {
		current.value = undefined;
	});
}
