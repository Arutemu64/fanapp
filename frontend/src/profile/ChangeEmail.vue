<script setup lang="ts">
import { useMutation } from '@tanstack/vue-query';
import { DialogClose } from 'reka-ui';
import { computed, shallowRef, useTemplateRef } from 'vue';

import { getApiErrorDetail } from '#lib/api/errors.js';
import {
	changeCurrentUserEmailMutation,
	confirmEmailCodeMutation
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { m } from '#lib/paraglide/messages.js';
import { isValidEmail, normalizeEmail } from '#lib/utils/validation.js';

import CodeForm from '../auth/CodeForm.vue';

defineProps<{ current: string | null }>();
const emit = defineEmits<{ saved: [message: string] }>();
const sendMutation = useMutation(changeCurrentUserEmailMutation());
const confirmMutation = useMutation(confirmEmailCodeMutation());
const busy = computed(() => sendMutation.isPending.value || confirmMutation.isPending.value);
const error = shallowRef('');
const email = shallowRef('');
const sent = shallowRef(false);
const verify = useTemplateRef<{ reset: () => void }>('verify');
function send() {
	if (busy.value) return;
	email.value = normalizeEmail(email.value);
	if (!isValidEmail(email.value)) {
		error.value = m.validation_email_format();
		return;
	}
	error.value = '';
	sendMutation.mutate(
		{ body: { newEmail: email.value } },
		{
			onSuccess: () => {
				sent.value = true;
				verify.value?.reset();
			},
			onError: (err) => {
				error.value = getApiErrorDetail(err) ?? m.email_change_send_code_failed();
			}
		}
	);
}
function confirm(code: string) {
	if (busy.value) return;
	error.value = '';
	confirmMutation.mutate(
		{ body: { code } },
		{
			onSuccess: () => emit('saved', m.email_confirmed()),
			onError: (err) => {
				error.value = getApiErrorDetail(err) ?? m.email_change_verify_failed();
			}
		}
	);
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
