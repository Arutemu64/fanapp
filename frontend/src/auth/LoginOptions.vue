<script setup lang="ts">
import { Mail } from '@lucide/vue';
import { useQuery } from '@tanstack/vue-query';
import { useEventListener, useTimeout } from '@vueuse/core';
import { computed, onScopeDispose, shallowRef } from 'vue';
import { useRoute } from 'vue-router';

import type { SocialProvider } from '#lib/api/generated/index.js';

import { getDeployment } from '#lib/api/deployment.js';
import { getPublicConfigOptions } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { m } from '#lib/paraglide/messages.js';
import { trackEvent } from '#lib/services/analytics.js';
import { loginTarget, useSessionStore } from '#lib/stores/session.js';

import { SOCIAL_PROVIDER_PRESENTATION as providers } from './providers';
defineEmits<{ email: [] }>();
const { settleLogout } = useSessionStore();
const route = useRoute();
const { data, isFetching, refetch } = useQuery(getPublicConfigOptions());
const enabled = computed(() => getDeployment(data.value)?.socialProviders);
const { isPending } = useTimeout(3500, { controls: true });
const opening = shallowRef<SocialProvider>();
const failed = shallowRef(false);
useEventListener('pageshow', () => (opening.value = undefined));
onScopeDispose(() => (opening.value = undefined));
function href(provider: SocialProvider) {
	const next = loginTarget(route.query.next);
	return (
		'/api/auth/oauth/' +
		provider +
		'/start' +
		(next === '/' ? '' : `?${new URLSearchParams({ next }).toString()}`)
	);
}
async function start(provider: SocialProvider) {
	if (opening.value) return;
	opening.value = provider;
	const ready = await settleLogout();
	if (opening.value !== provider) return;
	if (ready) {
		trackEvent('login-social-start', { provider });
		window.location.assign(href(provider));
	} else {
		failed.value = true;
		opening.value = undefined;
	}
}
</script>

<template>
	<p class="hint text-center">{{ m.login_intro() }} {{ m.login_signup_note() }}</p>
	<p v-if="failed" role="alert">{{ m.login_previous_logout_failed() }}</p>
	<a
		v-for="provider in enabled"
		:key="provider"
		class="secondary"
		:href="href(provider)"
		@click.prevent="start(provider)"
	>
		<component
			:is="providers[provider].icon"
			:class="providers[provider].iconClass"
			aria-hidden="true"
		/>
		{{
			opening === provider
				? m.login_opening_provider({ name: providers[provider].name })
				: m.login_via_provider({ name: providers[provider].name })
		}}
	</a>
	<template v-if="!enabled">
		<p v-if="isFetching" role="status" class="hint text-center">{{ m.common_loading() }}</p>
		<template v-else
			><p class="hint text-center" role="status">{{ m.login_providers_unavailable() }}</p>
			<button type="button" class="quiet" @click="refetch()">
				{{ m.common_retry() }}
			</button></template
		>
	</template>
	<button
		v-if="enabled || !isPending || !isFetching"
		type="button"
		class="secondary"
		@click="$emit('email')"
	>
		<Mail aria-hidden="true" class="size-5" />{{ m.login_via_email() }}
	</button>
</template>
