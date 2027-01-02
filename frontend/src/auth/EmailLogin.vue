<script setup lang="ts">
import { useMutation } from '@tanstack/vue-query';
import { useFocus } from '@vueuse/core';
import { computed, onScopeDispose, shallowRef, useTemplateRef, watch } from 'vue';
import { toast } from 'vue-sonner';

import { getApiErrorDetail } from '#lib/api/errors.js';
import {
	loginMutation,
	loginWithCodeMutation,
	requestLoginCodeMutation
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { m } from '#lib/paraglide/messages.js';
import { trackEvent } from '#lib/services/analytics.js';
import { useSessionStore } from '#lib/stores/session.js';
import { isValidEmail, normalizeEmail } from '#lib/utils/validation.js';

import CodeForm from './CodeForm.vue';
import PasswordField from './PasswordField.vue';
import { useCaptcha } from './useCaptcha';

const email = defineModel<string>({ required: true });
const { step } = defineProps<{ step: 'email' | 'password' | 'code' }>();
const emit = defineEmits<{ step: [step: 'email' | 'password' | 'code']; back: [] }>();
const { loggedIn, settleLogout } = useSessionStore();
const captcha = useCaptcha();
const password = shallowRef('');
const error = shallowRef('');
const preparing = shallowRef(false);
const verify = useTemplateRef<{ reset: () => void }>('verify');
const address = useTemplateRef('address');
const sendCode = useMutation(requestLoginCodeMutation());
const codeLogin = useMutation(loginWithCodeMutation());
const passwordLogin = useMutation(loginMutation());
const busy = computed(
	() =>
		preparing.value ||
		sendCode.isPending.value ||
		codeLogin.isPending.value ||
		passwordLogin.isPending.value
);
const focusPassword = computed(() => step === 'password' && !!email.value);
const { focused: addressFocused } = useFocus(address);
const scope = new AbortController();
const isDisposed = () => scope.signal.aborted;
onScopeDispose(() => scope.abort());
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
function signIn(code?: string) {
	return code
		? codeLogin.mutateAsync({ body: { email: email.value, code } })
		: passwordLogin.mutateAsync({ body: { email: email.value, password: password.value } });
}
async function request() {
	if (busy.value) return;
	error.value = '';
	preparing.value = true;
	try {
		const captchaToken = await captcha.take();
		if (isDisposed()) return;
		preparing.value = false;
		await sendCode.mutateAsync({ body: { email: email.value, captchaToken } });
		if (isDisposed()) return;
		if (verify.value) {
			verify.value.reset();
			toast.success(m.login_code_resent());
		} else emit('step', 'code');
	} catch (err) {
		if (!isDisposed()) error.value = getApiErrorDetail(err) ?? m.login_code_send_failed();
	} finally {
		preparing.value = false;
	}
}
async function authenticate(code?: string) {
	if (busy.value) return;
	error.value = '';
	preparing.value = true;
	try {
		if (!(await settleLogout())) {
			if (!isDisposed()) error.value = m.login_previous_logout_failed();
			return;
		}
		if (isDisposed()) return;
		preparing.value = false;
		await signIn(code);
		if (isDisposed()) return;
		preparing.value = true;
		await loggedIn();
		trackEvent('login', { method: code ? 'code' : 'password' });
		toast.success(m.login_success());
	} catch (err) {
		if (!isDisposed()) error.value = getApiErrorDetail(err) ?? m.login_failed_generic();
	} finally {
		preparing.value = false;
	}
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
