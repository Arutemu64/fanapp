<script setup lang="ts">
import { useFocus } from '@vueuse/core';
import { computed, onScopeDispose, shallowRef, useTemplateRef, watch } from 'vue';
import { toast } from 'vue-sonner';

import { login, loginWithCode, requestLoginCode } from '#lib/api/generated/index.js';
import { useAction } from '#lib/composables/useAction.js';
import { m } from '#lib/paraglide/messages.js';
import { trackEvent } from '#lib/services/analytics.js';
import { useSessionStore } from '#lib/stores/session.js';
import { isValidEmail, normalizeEmail } from '#lib/utils/validation.js';

import { Captcha } from './captcha';
import CodeForm from './CodeForm.vue';
import PasswordField from './PasswordField.vue';
const { step } = defineProps<{ step: 'email' | 'password' | 'code' }>();
const emit = defineEmits<{ step: [step: 'email' | 'password' | 'code']; back: [] }>();
const email = defineModel<string>({ required: true });
const { loggedIn, settleLogout } = useSessionStore();
const captcha = new Captcha();
const password = shallowRef('');
const verify = useTemplateRef<{ reset: () => void }>('verify');
const address = useTemplateRef('address');
const { busy, error, run } = useAction();
const focusPassword = computed(() => step === 'password' && !!email.value);
const { focused: addressFocused } = useFocus(address);
watch(
	() => step,
	(current) => {
		error.value = '';
		password.value = '';
		if (current === 'email') captcha.prefetch();
		if (current !== 'code' && !focusPassword.value) addressFocused.value = true;
	},
	{ immediate: true, flush: 'post' }
);
onScopeDispose(() => captcha.dispose());
function request() {
	return run(async (signal) => {
		const captchaToken = await captcha.take();
		await requestLoginCode({
			body: { email: email.value, captchaToken },
			throwOnError: true,
			signal
		});
		if (signal.aborted) return;
		if (verify.value) {
			verify.value.reset();
			toast.success(m.login_code_resent());
		} else emit('step', 'code');
	}, m.login_code_send_failed());
}
function authenticate(code?: string) {
	return run(async (signal) => {
		if (!(await settleLogout())) {
			error.value = m.login_previous_logout_failed();
			return;
		}
		const options = { signal, throwOnError: true } as const;
		if (code) await loginWithCode({ ...options, body: { email: email.value, code } });
		else await login({ ...options, body: { email: email.value, password: password.value } });
		await loggedIn();
		trackEvent('login', { method: code ? 'code' : 'password' });
		toast.success(m.login_success());
	}, m.login_failed_generic());
}
function submit() {
	email.value = normalizeEmail(email.value);
	if (!email.value) error.value = m.validation_email_required();
	else if (!isValidEmail(email.value)) error.value = m.validation_email_format();
	else if (step === 'email') void request();
	else if (!password.value.trim()) error.value = m.validation_password_required();
	else void authenticate();
}
</script>
<template>
	<CodeForm
		v-if="step === 'code'"
		ref="verify"
		login
		:busy
		:email
		:error
		@edit="error = ''"
		@submit="authenticate"
		@resend="request"
	/>
	<form v-else novalidate class="form-stack" @submit.prevent="submit" @input="error = ''">
		<label
			>{{ m.email_label() }}
			<input
				ref="address"
				v-model="email"
				type="email"
				autocomplete="username"
				name="email"
				autocapitalize="off"
				class="field"
				:readonly="busy"
				required
			/>
			<span v-if="step === 'email'" class="hint">{{ m.login_code_hint() }}</span>
		</label>
		<PasswordField
			v-if="step === 'password'"
			v-model="password"
			:focus-on-mount="focusPassword"
			:label="m.password_label()"
			:reveal-label="m.field_password()"
			autocomplete="current-password"
			:disabled="busy"
		/>
		<p v-if="error" role="alert">{{ error }}</p>
		<template v-if="step === 'email'">
			<button type="submit" class="action" :disabled="busy">
				{{ busy ? m.common_sending() : m.common_continue() }}
			</button>
			<button type="button" class="quiet" :disabled="busy" @click="emit('step', 'password')">
				{{ m.login_with_password() }}
			</button>
		</template>
		<template v-else>
			<button type="submit" class="action" :disabled="busy">
				{{ busy ? m.login_progress() : m.common_login() }}
			</button>
			<button type="button" class="quiet" :disabled="busy" @click="emit('back')">
				{{ m.login_with_code() }}
			</button>
		</template>
	</form>
</template>
