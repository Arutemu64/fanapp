import { MutationCache, QueryCache, QueryClient, VueQueryPlugin } from '@tanstack/vue-query';
import { useEventListener } from '@vueuse/core';
import { createPinia, disposePinia } from 'pinia';
import { createApp } from 'vue';
import { toast } from 'vue-sonner';

import { gotNoApiAnswer, isUnexpectedRequestError } from '#lib/api/errors.js';
import { restoreOffline } from '#lib/api/offline.js';
import '#lib/api/index.js';
import { watchBackgroundRefetchErrors } from '#lib/api/refetch.js';
import { m } from '#lib/paraglide/messages.js';
import { readSettings, startTelemetry } from '#lib/runtime.js';
import { watchPopstatePageViews } from '#lib/services/analytics.js';
import { useSessionStore } from '#lib/stores/session.js';

import App from './App.vue';
import { createAppRouter } from './router/index.js';
import './app.css';

const boot = Promise.withResolvers<ReturnType<typeof useSessionStore>>();
const router = createAppRouter(boot.promise);
const app = createApp(App);
const settings = readSettings(
	document.querySelector<HTMLMetaElement>('meta[name="fanapp-client"]')?.content
);
let captureException: Awaited<ReturnType<typeof startTelemetry>>;
if (settings) {
	try {
		captureException = await startTelemetry(app, settings);
	} catch (error) {
		console.error('Telemetry initialization failed', error);
	}
}
function reportUnexpected(error: unknown) {
	if (captureException && isUnexpectedRequestError(error))
		captureException(error, { tags: { source: 'tanstack-query' } });
}
const queryClient = new QueryClient({
	queryCache: new QueryCache({ onError: reportUnexpected }),
	mutationCache: new MutationCache({ onError: reportUnexpected }),
	defaultOptions: {
		mutations: { networkMode: 'always' },
		queries: {
			staleTime: 60_000,
			retry: (failures, error) => failures < 3 && gotNoApiAnswer(error)
		}
	}
});
const storage = await restoreOffline(queryClient);
const pinia = createPinia();
app.use(pinia).use(VueQueryPlugin, { queryClient });
const stopErrors = watchBackgroundRefetchErrors(queryClient, () => toast.error(m.refetch_failed()));
const stopFlush = useEventListener(document, 'visibilitychange', () => {
	if (document.hidden) storage.flush();
});
const stopPageViews = watchPopstatePageViews(router);
app.onUnmount(() => {
	stopFlush();
	stopErrors();
	stopPageViews();
	storage.dispose();
	disposePinia(pinia);
});
// Register the router before useSessionStore injects it, with guards already attached.
app.use(router);
const session = useSessionStore(pinia);
boot.resolve(session.reconnect(true).then(() => session));
app.mount('#app');
