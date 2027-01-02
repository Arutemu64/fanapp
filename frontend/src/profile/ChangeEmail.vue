<script setup lang="ts">
import { DialogClose } from 'reka-ui';
import { shallowRef, useTemplateRef } from 'vue';

import { changeCurrentUserEmail, confirmEmailCode } from '#lib/api/generated/index.js';
import { useAction } from '#lib/composables/useAction.js';
import { m } from '#lib/paraglide/messages.js';
import { isValidEmail, normalizeEmail } from '#lib/utils/validation.js';

import CodeForm from '../auth/CodeForm.vue';
defineProps<{ current: string | null }>();
const emit = defineEmits<{ saved: [message: string] }>();
const { run, busy, error } = useAction();
const email = shallowRef('');
const sent = shallowRef(false);
const verify = useTemplateRef<{ reset: () => void }>('verify');
function send() {
	email.value = normalizeEmail(email.value);
	if (!isValidEmail(email.value)) {
		error.value = m.validation_email_format();
		return;
	}
	return run(async (signal) => {
		await changeCurrentUserEmail({ body: { newEmail: email.value }, throwOnError: true, signal });
		sent.value = true;
		verify.value?.reset();
	}, m.email_change_send_code_failed());
}
function confirm(code: string) {
	return run(async (signal) => {
		await confirmEmailCode({ body: { code }, throwOnError: true, signal });
		emit('saved', m.email_confirmed());
	}, m.email_change_verify_failed());
}
</script>
<template>
	<CodeForm
		v-if="sent"
		ref="verify"
		:busy
		:email
		:error
		@edit="error = ''"
		@submit="confirm"
		@resend="send"
	/>
	<form v-else class="form-stack" novalidate @submit.prevent="send">
		<p v-if="current" class="wrap-anywhere">{{ m.email_current_label() }} · {{ current }}</p>
		<label
			>{{ m.email_new_label()
			}}<input
				v-model="email"
				type="email"
				class="field"
				autocomplete="email"
				:readonly="busy"
				@input="error = ''"
		/></label>
		<p class="hint">{{ current ? m.email_change_hint() : m.email_add_hint() }}</p>
		<p v-if="error" role="alert">{{ error }}</p>
		<button type="submit" class="action" :disabled="busy">
			{{ current ? m.email_send_code() : m.email_add_address() }}
		</button>
		<DialogClose class="secondary">{{ m.common_cancel() }}</DialogClose>
	</form>
</template>
