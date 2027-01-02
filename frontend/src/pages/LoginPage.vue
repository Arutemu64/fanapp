<script setup lang="ts">
import { ArrowLeft } from '@lucide/vue';
import { useTitle } from '@vueuse/core';
import { computed, shallowRef } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { m } from '#lib/paraglide/messages.js';

import EmailLogin from '../auth/EmailLogin.vue';
import LoginOptions from '../auth/LoginOptions.vue';
import { useOAuthError } from '../auth/useOAuthError';
useTitle(m.document_title({ title: m.login_title() }));
const route = useRoute();
const router = useRouter();
const email = shallowRef('');
const step = computed<'options' | 'email' | 'password' | 'code'>(() => {
	if (route.hash === '#code') return email.value ? 'code' : 'email';
	if (route.hash === '#password') return 'password';
	return route.hash === '#email' ? 'email' : 'options';
});
function go(next: 'email' | 'password' | 'code') {
	void router.push({ query: route.query, hash: '#' + next });
}
useOAuthError('oauthLoginError', { cancelled: m.login_cancelled, failed: m.login_failed });
</script>

<template>
	<div class="mx-auto max-w-sm sm:mt-12">
		<section class="panel form-stack p-5">
			<button
				v-if="step !== 'options'"
				type="button"
				class="quiet -ml-4 self-start"
				@click="router.back()"
			>
				<ArrowLeft class="size-5" aria-hidden="true" />{{ m.common_back() }}
			</button>
			<h1 class="text-center text-headline">{{ m.login_title() }}</h1>
			<LoginOptions v-if="step === 'options'" @email="go('email')" />
			<EmailLogin v-else v-model="email" :step @step="go" @back="router.back()" />
		</section>
		<RouterLink v-if="step === 'options'" class="quiet mt-3 w-full" to="/">{{
			m.login_continue_guest()
		}}</RouterLink>
	</div>
</template>
