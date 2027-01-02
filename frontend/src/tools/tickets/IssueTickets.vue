<script setup lang="ts">
import { useMutation, useQueryClient } from '@tanstack/vue-query';
import { useClipboard } from '@vueuse/core';
import { v7 as uuidv7 } from 'uuid';
import { shallowRef } from 'vue';
import { toast } from 'vue-sonner';

import type { UserRole } from '#lib/api/generated/index.js';

import { getApiErrorCode, getApiErrorDetail, getApiFieldError } from '#lib/api/errors.js';
import {
	createTicketBatchMutation,
	listTicketsQueryKey
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { USER_ROLES } from '#lib/constants/users.js';
import { m } from '#lib/paraglide/messages.js';
import { getRoleLabel } from '#lib/utils/users.js';
const client = useQueryClient();
const role = shallowRef<UserRole>('visitor');
const amount = shallowRef(10);
const error = shallowRef('');
const barcodes = shallowRef<string[]>([]);
const { copy, isSupported } = useClipboard();
const bounds = { min: 1, max: 100 };
let batchId = uuidv7();
const { mutate, isPending } = useMutation({
	...createTicketBatchMutation(),
	onSuccess: (data) => {
		batchId = uuidv7();
		barcodes.value = data.barcodes;
		toast.success(m.tickets_generated({ count: data.barcodes.length }));
		void client.invalidateQueries({ queryKey: listTicketsQueryKey() });
	},
	onError: (err) => {
		if (getApiErrorCode(err) === 'TICKET_BATCH_ALREADY_EXISTS') batchId = uuidv7();
		error.value =
			getApiFieldError(err, 'amount') ?? getApiErrorDetail(err) ?? m.tickets_generate_failed();
	}
});
function issue() {
	if (!Number.isInteger(amount.value) || amount.value < bounds.min || amount.value > bounds.max) {
		error.value = m.tickets_amount_validation(bounds);
		return;
	}
	error.value = '';
	mutate({ body: { role: role.value, amount: amount.value, batchId } });
}
async function copyCodes() {
	try {
		await copy(barcodes.value.join('\n'));
		toast.success(m.tickets_copied());
	} catch {
		toast.error(m.tickets_copy_failed());
	}
}
</script>

<template>
	<form class="form-stack" novalidate @submit.prevent="issue">
		<p>{{ m.tickets_description() }}</p>
		<label
			>{{ m.common_role()
			}}<select v-model="role" class="field" :disabled="isPending">
				<option v-for="r in USER_ROLES" :key="r" :value="r">{{ getRoleLabel(r) }}</option>
			</select></label
		>
		<p class="hint">{{ m.tickets_role_hint() }}</p>
		<label
			>{{ m.tickets_amount_label()
			}}<input
				v-model.number="amount"
				type="number"
				inputmode="numeric"
				v-bind="bounds"
				class="field"
				:disabled="isPending"
		/></label>
		<p class="hint">{{ m.tickets_amount_hint(bounds) }}</p>
		<p v-if="error" role="alert">{{ error }}</p>
		<button type="submit" class="action" :disabled="isPending">
			{{ isPending ? m.tickets_generating() : m.tickets_generate_action() }}
		</button>
		<template v-if="barcodes.length">
			<h2 class="text-section">{{ m.tickets_ready({ count: barcodes.length }) }}</h2>
			<pre class="panel p-4 select-all">{{ barcodes.join('\n') }}</pre>
			<button v-if="isSupported" type="button" class="secondary" @click="copyCodes">
				{{ m.common_copy() }}
			</button>
			<p class="hint">{{ m.tickets_copy_hint() }}</p>
		</template>
	</form>
</template>
