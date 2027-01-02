<script setup lang="ts">
import { useMutation, useQueryClient } from '@tanstack/vue-query';
import { v7 as uuidv7 } from 'uuid';
import { ref, shallowRef } from 'vue';
import { toast } from 'vue-sonner';

import type { UserRole } from '#lib/api/generated/index.js';

import { getApiErrorCode, getApiErrorDetail, getApiFieldError } from '#lib/api/errors.js';
import {
	listBroadcastsQueryKey,
	sendBroadcastMutation
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { BROADCAST_BODY_MAX_LENGTH } from '#lib/constants/notifications.js';
import { m } from '#lib/paraglide/messages.js';

import { audience } from './audience.js';
import BroadcastHistory from './BroadcastHistory.vue';
const client = useQueryClient();
const text = shallowRef('');
const roles = ref<UserRole[]>([]);
const error = shallowRef('');
let mailingId = uuidv7();
const { mutate, isPending } = useMutation({
	...sendBroadcastMutation(),
	onSuccess: () => {
		mailingId = uuidv7();
		text.value = '';
		roles.value = [];
		toast.success(m.broadcast_started());
		void client.invalidateQueries({ queryKey: listBroadcastsQueryKey() });
	},
	onError: (err) => {
		if (getApiErrorCode(err) === 'MAILING_ALREADY_EXISTS') mailingId = uuidv7();
		error.value =
			getApiFieldError(err, 'body') ??
			getApiFieldError(err, 'roles') ??
			getApiErrorDetail(err) ??
			m.broadcast_start_failed();
	}
});
function send() {
	if (!text.value.trim()) error.value = m.broadcast_validation_text();
	else if (!roles.value.length) error.value = m.broadcast_validation_roles();
	else {
		error.value = '';
		mutate({ body: { mailingId, body: text.value.trim(), roles: [...roles.value] } });
	}
}
</script>

<template>
	<p>{{ m.broadcast_description() }}</p>
	<form class="form-stack" @submit.prevent="send">
		<label
			>{{ m.broadcast_text_label()
			}}<textarea
				v-model="text"
				class="field py-3 font-normal"
				rows="5"
				:maxlength="BROADCAST_BODY_MAX_LENGTH"
				:placeholder="m.broadcast_text_placeholder()"
				:disabled="isPending"
				@input="error = ''"
			/>
		</label>
		<div class="hint">
			{{ m.broadcast_text_hint() }}
			{{ m.broadcast_chars_left({ count: BROADCAST_BODY_MAX_LENGTH - text.length }) }}
		</div>
		<fieldset :disabled="isPending" @change="error = ''">
			<legend class="mb-2 font-medium">{{ m.broadcast_roles_label() }}</legend>
			<div class="panel divide-y">
				<label
					v-for="(label, role) in audience"
					:key="role"
					class="min-h-12 grid-cols-[auto_1fr] items-center px-4"
				>
					<input v-model="roles" type="checkbox" class="size-5 accent-primary" :value="role" />{{
						label()
					}}
				</label>
			</div>
		</fieldset>
		<p v-if="error" role="alert">{{ error }}</p>
		<button type="submit" class="action" :disabled="isPending">
			{{ isPending ? m.common_sending() : m.broadcast_submit() }}
		</button>
	</form>
	<BroadcastHistory />
</template>
