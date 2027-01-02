<script setup lang="ts">
import { useMutation } from '@tanstack/vue-query';
import { DialogClose } from 'reka-ui';
import { computed, shallowRef } from 'vue';

import type { CurrentUserResponse } from '#lib/api/generated/index.js';

import { getApiErrorCode, getApiErrorDetail } from '#lib/api/errors.js';
import { changeCurrentUserPasswordMutation } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { m } from '#lib/paraglide/messages.js';
import { useSessionStore } from '#lib/stores/session.js';

import PasswordField from '../auth/PasswordField.vue';

const { user } = defineProps<{ user: CurrentUserResponse }>();
const emit = defineEmits<{ saved: [message: string] }>();
const { refresh } = useSessionStore();
const { mutate, isPending: busy } = useMutation(changeCurrentUserPasswordMutation());
const error = shallowRef('');
const oldPassword = shallowRef('');
const password = shallowRef('');
const needsOld = computed(() => user.hasPassword && !user.canRecoverPassword);
function save() {
	if (busy.value) return;
	if (Array.from(password.value.trim()).length < 15 || password.value.length > 128) {
		error.value = m.password_length_range({ min: 15, max: 128 });
		return;
	}
	error.value = '';
	mutate(
		{
			body: {
				oldPassword: needsOld.value ? oldPassword.value : undefined,
				newPassword: password.value
			}
		},
		{
			onSuccess: () =>
				emit('saved', user.hasPassword ? m.password_changed() : m.password_set_done()),
			onError: (err) => {
				if (user.canRecoverPassword && getApiErrorCode(err) === 'INCORRECT_PASSWORD')
					void refresh().catch(() => {});
				error.value = getApiErrorDetail(err) ?? m.password_change_failed();
			}
		}
	);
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
