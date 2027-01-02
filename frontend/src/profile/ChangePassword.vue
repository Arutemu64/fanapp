<script setup lang="ts">
import { DialogClose } from 'reka-ui';
import { computed, shallowRef } from 'vue';

import { getApiErrorCode } from '#lib/api/errors.js';
import { changeCurrentUserPassword, type CurrentUserResponse } from '#lib/api/generated/index.js';
import { useAction } from '#lib/composables/useAction.js';
import { m } from '#lib/paraglide/messages.js';
import { useSessionStore } from '#lib/stores/session.js';

import PasswordField from '../auth/PasswordField.vue';
const { user } = defineProps<{ user: CurrentUserResponse }>();
const emit = defineEmits<{ saved: [message: string] }>();
const { refresh } = useSessionStore();
const { run, busy, error } = useAction();
const oldPassword = shallowRef('');
const password = shallowRef('');
const needsOld = computed(() => user.hasPassword && !user.canRecoverPassword);
function save() {
	if (Array.from(password.value.trim()).length < 15 || password.value.length > 128) {
		error.value = m.password_length_range({ min: 15, max: 128 });
		return;
	}
	return run(async (signal) => {
		try {
			await changeCurrentUserPassword({
				body: {
					oldPassword: needsOld.value ? oldPassword.value : undefined,
					newPassword: password.value
				},
				throwOnError: true,
				signal
			});
			emit('saved', user.hasPassword ? m.password_changed() : m.password_set_done());
		} catch (reason) {
			if (user.canRecoverPassword && getApiErrorCode(reason) === 'INCORRECT_PASSWORD')
				await refresh();
			throw reason;
		}
	}, m.password_change_failed());
}
</script>
<template>
	<form class="form-stack" novalidate @submit.prevent="save" @input="error = ''">
		<input v-if="user.email" type="hidden" autocomplete="username" :value="user.email" />
		<p v-if="user.hasPassword" class="hint">
			{{ user.canRecoverPassword ? m.signin_recovery_ready() : m.signin_recovery_hint() }}
		</p>
		<PasswordField
			v-if="needsOld"
			v-model="oldPassword"
			autocomplete="current-password"
			:disabled="busy"
			:label="m.password_old_label()"
			:reveal-label="m.password_old_reveal()"
		/>
		<PasswordField
			v-model="password"
			autocomplete="new-password"
			:disabled="busy"
			:label="m.password_new_label()"
			:reveal-label="m.field_new_password()"
		/>
		<p class="hint">{{ m.validation_min_chars({ count: 15 }) }}</p>
		<p v-if="error" role="alert">{{ error }}</p>
		<button type="submit" class="action" :disabled="busy">
			{{ user.hasPassword ? m.password_change_action() : m.password_set_action() }}
		</button>
		<DialogClose class="secondary">{{ m.common_cancel() }}</DialogClose>
	</form>
</template>
