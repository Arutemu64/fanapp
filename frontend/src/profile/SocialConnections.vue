<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query';
import { computed, shallowRef } from 'vue';

import { getDeployment } from '#lib/api/deployment.js';
import { getPublicConfigOptions } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import {
	type CurrentUserResponse,
	type SocialProvider,
	startAccountLink,
	unlinkSocialAccount
} from '#lib/api/generated/index.js';
import { useAction } from '#lib/composables/useAction.js';
import { m } from '#lib/paraglide/messages.js';

import { SOCIAL_PROVIDER_PRESENTATION as providers } from '../auth/providers';
const { user } = defineProps<{ user: CurrentUserResponse }>();
const emit = defineEmits<{ saved: [message: string] }>();
const { data } = useQuery(getPublicConfigOptions());
const { run, busy, error } = useAction();
const confirming = shallowRef<SocialProvider>();
const rows = computed(() => {
	const enabled = getDeployment(data.value)?.socialProviders ?? [];
	const linked = user.socialIdentities.map((s) => s.provider);
	return [...new Set([...enabled, ...linked])].map((provider) => ({
		provider,
		...providers[provider],
		identity: user.socialIdentities.find((s) => s.provider === provider)
	}));
});
function connect(provider: SocialProvider) {
	return run(async (signal) => {
		const { data: link } = await startAccountLink({
			path: { provider },
			signal,
			throwOnError: true
		});
		const target = new URL(link.authorizationUrl);
		if (target.protocol !== 'https:') throw new Error('Invalid OAuth destination');
		window.location.assign(target.href);
	}, m.account_link_failed());
}
function unlink(provider: SocialProvider) {
	return run(async (signal) => {
		await unlinkSocialAccount({ path: { provider }, signal, throwOnError: true });
		confirming.value = undefined;
		emit('saved', m.social_unlinked_toast({ name: providers[provider].name }));
	}, m.account_link_failed());
}
</script>
<template>
	<div
		v-for="{ provider, icon, iconClass, name, identity } in rows"
		:key="provider"
		class="menu-row flex-wrap"
	>
		<component :is="icon" :class="iconClass" aria-hidden="true" />
		<div class="min-w-0 flex-1">
			{{ name }}
			<p class="hint">
				{{
					!identity
						? m.social_not_connected()
						: identity.canUnlink
							? m.social_connected()
							: m.social_connected_need_email()
				}}
			</p>
		</div>
		<button
			v-if="!identity"
			type="button"
			class="secondary"
			:disabled="busy"
			@click="connect(provider)"
		>
			{{ m.common_connect() }}
		</button>
		<template v-else-if="identity.canUnlink">
			<button
				v-if="confirming !== provider"
				type="button"
				class="secondary"
				:disabled="busy"
				@click="confirming = provider"
			>
				{{ m.common_unlink() }}
			</button>
			<div v-else class="basis-full">
				<p>{{ m.social_unlink_confirm({ name }) }}</p>
				<button
					type="button"
					class="quiet text-destructive"
					:disabled="busy"
					@click="unlink(provider)"
				>
					{{ m.common_unlink() }}
				</button>
				<button type="button" class="quiet" :disabled="busy" @click="confirming = undefined">
					{{ m.common_cancel() }}
				</button>
			</div>
		</template>
	</div>
	<p v-if="error" class="p-4 text-destructive" role="alert">{{ error }}</p>
</template>
