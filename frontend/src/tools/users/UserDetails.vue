<script setup lang="ts">
import { useMutation, useQuery, useQueryClient } from '@tanstack/vue-query';
import { storeToRefs } from 'pinia';
import { computed, proxyRefs, shallowRef } from 'vue';
import { toast } from 'vue-sonner';

import { getApiErrorDetail } from '#lib/api/errors.js';
import {
	getCurrentUserQueryKey,
	getUserOptions,
	listTicketsQueryKey,
	unlinkUserTicketMutation
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { useQueryView } from '#lib/composables/useQueryView.js';
import { m } from '#lib/paraglide/messages.js';
import { useSessionStore } from '#lib/stores/session.js';
import { formatFestivalDateTime } from '#lib/utils/formatters.js';
import { canManageUsers } from '#lib/utils/permissions.js';
import { buildSocialProfileUrl, getRoleLabel, getSocialProviderLabel } from '#lib/utils/users.js';

import QueryState from '../../components/QueryState.vue';
import AlertDialogModal from '../../components/ui/AlertDialogModal.vue';
import { refreshUser } from './refreshUser.js';
import UserAccess from './UserAccess.vue';
const { id } = defineProps<{ id: string }>();
const { user } = storeToRefs(useSessionStore());
const client = useQueryClient();
const query = proxyRefs(
	useQuery(() => ({ ...getUserOptions({ path: { userId: id } }), staleTime: 0 }))
);
const view = useQueryView(query, m.user_load_failed());
const socialLinks = computed(() =>
	(query.data?.socialLinks ?? []).map((link) => ({
		...link,
		label: getSocialProviderLabel(link.provider),
		href: buildSocialProfileUrl(link.provider, link.id)
	}))
);
const confirm = shallowRef(false);
const unlink = useMutation({
	...unlinkUserTicketMutation(),
	onSuccess: async () => {
		confirm.value = false;
		toast.success(m.ticket_unlinked_toast());
		await Promise.all([
			refreshUser(client, id),
			client.invalidateQueries({ queryKey: listTicketsQueryKey() }),
			client.invalidateQueries({ queryKey: getCurrentUserQueryKey() })
		]);
	},
	onError: (err) => toast.error(getApiErrorDetail(err) ?? m.ticket_unlink_failed())
});
</script>
<template>
	<QueryState v-slot="{ data: profile }" :view="view">
		<section class="form-stack panel p-4">
			<h2 class="text-section">{{ profile.username }}</h2>
			<p>
				{{ getRoleLabel(profile.role) }} <span class="hint">{{ profile.id }}</span>
			</p>
			<dl class="grid gap-2">
				<div>
					<dt class="hint">{{ m.user_email() }}</dt>
					<dd>{{ profile.email ?? '—' }}</dd>
				</div>
				<div>
					<dt class="hint">{{ m.user_registered() }}</dt>
					<dd>{{ formatFestivalDateTime(profile.createdAt) }}</dd>
				</div>
				<div>
					<dt class="hint">{{ m.ticket_number_label() }}</dt>
					<dd>{{ profile.ticketBarcode ?? '—' }}</dd>
				</div>
			</dl>
			<template v-if="profile.ticketBarcode && canManageUsers(user)">
				<button type="button" class="secondary" @click="confirm = true">
					{{ m.ticket_unlink_action() }}
				</button>
				<AlertDialogModal v-model:open="confirm" :title="m.ticket_unlink_confirm_title()">
					<template #description>{{
						m.ticket_unlink_confirm_description({ username: profile.username })
					}}</template>
					<template #actions
						><button
							type="button"
							class="action"
							:disabled="unlink.isPending.value"
							@click="unlink.mutate({ path: { userId: id } })"
						>
							{{ m.common_unlink() }}
						</button></template
					>
				</AlertDialogModal>
			</template>
		</section>
		<UserAccess :profile="profile" />
		<section class="panel p-4">
			<h2 class="text-section">{{ m.user_linked_accounts() }}</h2>
			<p v-if="!profile.socialLinks.length" class="hint">{{ m.user_no_linked_accounts() }}</p>
			<div
				v-for="link in socialLinks"
				:key="link.provider"
				class="flex flex-wrap items-center justify-between"
			>
				{{ link.label }} {{ link.id }}
				<a
					v-if="link.href"
					:href="link.href"
					target="_blank"
					rel="noopener noreferrer"
					class="quiet"
					>{{ m.common_open() }}</a
				>
			</div>
		</section>
	</QueryState>
</template>
