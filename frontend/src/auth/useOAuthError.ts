import { onMounted } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import { toast } from 'vue-sonner';

export function useOAuthError(param: string, messages: Record<string, () => string>) {
	const router = useRouter();
	const route = useRoute();
	onMounted(() => {
		const code = route.query[param];
		const message =
			typeof code === 'string' && Object.hasOwn(messages, code) ? messages[code] : undefined;
		if (!message) return;
		toast(message());
		const { [param]: _, ...query } = route.query;
		void router.replace({ query, hash: route.hash });
	});
}
