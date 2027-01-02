<script setup lang="ts">
import { useMutation, useQueryClient } from '@tanstack/vue-query';
import { computed, ref, shallowRef } from 'vue';
import { toast } from 'vue-sonner';

import type { TCloudEventRoleResponse } from '#lib/api/generated/index.js';

import { getApiErrorDetail } from '#lib/api/errors.js';
import {
	getTcloudEventRolesQueryKey,
	setTcloudEventRolesMutation
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { USER_ROLES } from '#lib/constants/users.js';
import { m } from '#lib/paraglide/messages.js';
import { getRoleLabel } from '#lib/utils/users.js';
const { initial } = defineProps<{ initial: TCloudEventRoleResponse[] }>();
const client = useQueryClient();
let key = 0;
const rows = ref(initial.map((row) => ({ ...row, key: key++ })));
const eventRoles = computed(() =>
	rows.value.map((row) => ({ eventId: row.eventId.trim(), role: row.role }))
);
const saved = shallowRef(JSON.stringify(eventRoles.value));
const isUnchanged = computed(() => saved.value === JSON.stringify(eventRoles.value));
const error = shallowRef('');
const { mutate, isPending } = useMutation({
	...setTcloudEventRolesMutation(),
	onSuccess: (_, vars) => {
		saved.value = JSON.stringify(vars.body.eventRoles);
		toast.success(m.tcloud_roles_saved());
		void client.invalidateQueries({ queryKey: getTcloudEventRolesQueryKey() });
	},
	onError: (err) => (error.value = getApiErrorDetail(err) ?? m.settings_save_failed())
});
function save() {
	const ids = eventRoles.value.map((row) => row.eventId);
	if (ids.includes('')) error.value = m.tcloud_roles_validation_required();
	else if (new Set(ids).size !== ids.length) error.value = m.tcloud_roles_validation_duplicate();
	else {
		error.value = '';
		mutate({ body: { eventRoles: eventRoles.value } });
	}
}
</script>

<template>
	<form class="form-stack" @submit.prevent="save">
		<p class="hint">{{ m.tcloud_roles_description() }}</p>
		<p v-if="!rows.length">{{ m.tcloud_roles_empty() }}</p>
		<fieldset
			v-for="(row, index) in rows"
			:key="row.key"
			:disabled="isPending"
			class="grid min-w-0 gap-2"
		>
			<label
				>{{ m.tcloud_roles_event_label({ number: index + 1 })
				}}<input
					v-model="row.eventId"
					maxlength="100"
					class="field"
					:placeholder="m.tcloud_roles_event_placeholder()"
			/></label>
			<select
				v-model="row.role"
				class="field"
				:aria-label="m.tcloud_roles_role_label({ number: index + 1 })"
			>
				<option v-for="r in USER_ROLES" :key="r" :value="r">{{ getRoleLabel(r) }}</option>
			</select>
			<button type="button" class="quiet" @click="rows.splice(index, 1)">
				{{ m.tcloud_roles_remove({ number: index + 1 }) }}
			</button>
		</fieldset>
		<button
			v-if="rows.length < 100"
			type="button"
			class="secondary"
			:disabled="isPending"
			@click="rows.push({ eventId: '', role: 'visitor', key: key++ })"
		>
			{{ m.tcloud_roles_add() }}
		</button>
		<p v-else>{{ m.tcloud_roles_limit({ max: 100 }) }}</p>
		<p v-if="error" role="alert">{{ error }}</p>
		<button type="submit" class="action" :disabled="isPending || isUnchanged">
			{{ m.common_save() }}
		</button>
	</form>
</template>
