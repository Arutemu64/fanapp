<script setup lang="ts">
import { useCountdown, useFocus, whenever } from '@vueuse/core';
import { shallowRef, useId, useTemplateRef } from 'vue';

import { m } from '#lib/paraglide/messages.js';
const {
	email,
	busy,
	error,
	login = false
} = defineProps<{ email: string; busy: boolean; error: string; login?: boolean }>();
const emit = defineEmits<{ submit: [code: string]; resend: []; edit: [] }>();
const hintId = useId();
const code = shallowRef('');
const input = useTemplateRef('input');
const { focused } = useFocus(input, { initialValue: true });
const { remaining, start: startCountdown } = useCountdown(60);
startCountdown();
whenever(
	() => error,
	() => {
		code.value = '';
		focused.value = true;
	},
	{ flush: 'post' }
);
function edit() {
	emit('edit');
	code.value = code.value.replace(/\D/g, '').slice(0, 6);
	if (code.value.length === 6 && !busy) emit('submit', code.value);
}
function reset() {
	code.value = '';
	startCountdown();
	focused.value = true;
}
defineExpose({ reset });
</script>

<template>
	<form class="form-stack" @submit.prevent="emit('submit', code)">
		<p class="wrap-anywhere">{{ login ? m.login_code_sent_to({ email }) : email }}</p>
		<label
			>{{ m.verification_code_label() }}
			<input
				ref="input"
				v-model="code"
				class="field text-center text-xl tracking-[0.3em] tabular-nums"
				autocomplete="one-time-code"
				inputmode="numeric"
				:readonly="busy"
				:aria-describedby="hintId"
				:aria-invalid="!!error"
				@input="edit"
			/>
			<span :id="hintId" class="hint">{{
				login ? m.login_code_hint_with_spam() : m.verification_code_hint()
			}}</span>
		</label>
		<p v-if="error" role="alert">{{ error }}</p>
		<button type="submit" class="action" :disabled="busy || code.length !== 6">
			{{ busy ? m.common_checking() : login ? m.login_via_code() : m.email_confirm_code() }}
		</button>
		<button type="button" class="quiet" :disabled="busy || remaining > 0" @click="emit('resend')">
			{{ remaining ? m.verification_resend_countdown({ remaining }) : m.verification_resend() }}
		</button>
	</form>
</template>
