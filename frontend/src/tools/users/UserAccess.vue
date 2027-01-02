<script setup lang="ts">
import { useMutation, useQueryClient } from '@tanstack/vue-query';
import { storeToRefs } from 'pinia';
import { computed, shallowRef } from 'vue';
import { toast } from 'vue-sonner';

import type { Permission, UserDetailsResponse, UserRole } from '#lib/api/generated/index.js';

import { getApiErrorDetail } from '#lib/api/errors.js';
import {
	grantUserPermissionMutation,
	revokeUserPermissionMutation,
	setUserRoleMutation
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { USER_ROLES } from '#lib/constants/users.js';
import { m } from '#lib/paraglide/messages.js';
import { useSessionStore } from '#lib/stores/session.js';
import { canManagePermissions, canManageUsers, PERMISSION_LABELS } from '#lib/utils/permissions.js';
import { getRoleLabel } from '#lib/utils/users.js';

import SwitchRow from '../../components/ui/SwitchRow.vue';
import { refreshUser } from './refreshUser.js';
const { profile } = defineProps<{ profile: UserDetailsResponse }>();
const { user } = storeToRefs(useSessionStore());
const client = useQueryClient();
const self = computed(() => user.value?.id === profile.id);
const assignable = (Object.keys(PERMISSION_LABELS) as Permission[]).filter((key) => key !== '*');
const selected = shallowRef<UserRole>();
const role = computed({
	get: () => selected.value ?? profile.role,
	set: (value) => (selected.value = value)
});
const save = useMutation({
	...setUserRoleMutation(),
	onSuccess: async (_, variables) => {
		toast.success(m.role_changed({ role: getRoleLabel(variables.body.role) }));
		await refreshUser(client, profile.id);
		selected.value = undefined;
	},
	onError: (err) => toast.error(getApiErrorDetail(err) ?? m.role_change_failed())
});
const refresh = () => refreshUser(client, profile.id);
const grant = useMutation({ ...grantUserPermissionMutation(), onSuccess: refresh });
const revoke = useMutation({ ...revokeUserPermissionMutation(), onSuccess: refresh });
function change(permission: Permission, checked: boolean) {
	const mutation = checked ? grant : revoke;
	mutation.mutate(
		{ path: { userId: profile.id, permission } },
		{ onError: (err) => toast.error(getApiErrorDetail(err) ?? m.permission_change_failed()) }
	);
}
</script>

<template>
	<section class="panel space-y-3 p-4">
		<h2 class="text-section">{{ m.access_title() }}</h2>
		<p v-if="self" class="hint">{{ m.access_self_note() }}</p>
		<form
			v-if="!self && canManageUsers(user)"
			class="form-stack"
			@submit.prevent="save.mutate({ path: { userId: profile.id }, body: { role } })"
		>
			<label
				>{{ m.common_role()
				}}<select v-model="role" class="field" :disabled="save.isPending.value">
					<option v-for="r in USER_ROLES" :key="r" :value="r">{{ getRoleLabel(r) }}</option>
				</select></label
			>
			<p class="hint">{{ m.access_role_hint() }}</p>
			<button
				v-if="role !== profile.role"
				type="submit"
				class="action"
				:disabled="save.isPending.value"
			>
				{{ m.access_save_role() }}
			</button>
		</form>
		<h3 class="font-medium">{{ m.access_permissions_title() }}</h3>
		<p v-if="profile.permissions.includes('*')">{{ m.access_full_note() }}</p>
		<div v-if="!self && canManagePermissions(user)" class="-mx-4 divide-y">
			<SwitchRow
				v-for="key in assignable"
				:key="key"
				:title="PERMISSION_LABELS[key]()"
				:checked="profile.permissions.includes(key)"
				:disabled="grant.isPending.value || revoke.isPending.value"
				@change="change(key, $event)"
			/>
		</div>
		<template v-else-if="!profile.permissions.includes('*')">
			<p v-if="!profile.permissions.length" class="hint">{{ m.access_no_permissions() }}</p>
			<p v-for="key in profile.permissions" :key="key">{{ PERMISSION_LABELS[key]() }}</p>
		</template>
	</section>
</template>
