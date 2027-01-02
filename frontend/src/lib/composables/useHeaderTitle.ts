import { createInjectionState } from '@vueuse/core';
import { onScopeDispose, shallowRef } from 'vue';

type TitleGetter = () => string | undefined;

interface DynamicTitle {
	header: TitleGetter;
	document?: TitleGetter;
}

const [provideHeaderTitle, injectHeaderTitle] = createInjectionState(() =>
	shallowRef<DynamicTitle>()
);

export { provideHeaderTitle };

export function useHeaderTitle(header: TitleGetter, document?: TitleGetter) {
	const current = injectHeaderTitle();
	if (!current) throw new Error('Missing header title provider');
	current.value = { header, document };
	onScopeDispose(() => {
		current.value = undefined;
	});
}
