<script setup lang="ts">
import { LockKeyhole, Mail } from '@lucide/vue';
import { useTitle } from '@vueuse/core';
import { storeToRefs } from 'pinia';
import { DialogRoot } from 'reka-ui';
import { computed, shallowRef, watch } from 'vue';
import { toast } from 'vue-sonner';

import { m } from '#lib/paraglide/messages.js';
import { useSessionStore } from '#lib/stores/session.js';
import { getAvatarDataUri } from '#lib/utils/avatar.js';
import { getRoleLabel } from '#lib/utils/users.js';

import { useOAuthError } from '../auth/useOAuthError';
import DialogContent from '../components/ui/DialogContent.vue';
import ChangeEmail from '../profile/ChangeEmail.vue';
import ChangePassword from '../profile/ChangePassword.vue';
import EditProfile from '../profile/EditProfile.vue';
import SocialConnections from '../profile/SocialConnections.vue';
useTitle(m.document_title({ title: m.account_title() }));
const session = useSessionStore();
const { user, reachable } = storeToRefs(session);
const { refresh, signOut } = session;
const modal = shallowRef<'edit' | 'password' | 'email'>();
watch(reachable, (online) => {
	if (!online) modal.value = undefined;
});
const title = computed(() => {
	if (modal.value === 'edit') return m.profile_edit_title();
	if (modal.value === 'email')
		return user.value?.email ? m.email_modal_title_change() : m.email_modal_title_add();
	return user.value?.hasPassword ? m.password_modal_title_change() : m.password_modal_title_set();
});
async function saved(message: string) {
	modal.value = undefined;
	toast.success(message);
	await refresh().catch(() => toast.error(m.error_connection_failed()));
}
useOAuthError('oauthLinkError', {
	cancelled: m.account_link_cancelled,
	failed: m.account_link_failed,
	linked_to_another_account: m.account_link_conflict,
	user_already_has_provider: m.account_link_provider_taken,
	session_changed: m.account_link_initiator_mismatch
});
</script>
<template>
	<div v-if="user" class="mx-auto max-w-2xl space-y-4">
		<h1 class="text-headline">{{ m.account_title() }}</h1>
		<div class="flex flex-wrap items-center gap-3">
			<img :src="getAvatarDataUri(user.avatarSeed)" alt="" class="size-16 rounded-full bg-muted" />
			<div class="min-w-24 flex-1 wrap-anywhere">
				<strong>@{{ user.username }}</strong>
				<p class="hint">{{ getRoleLabel(user.role) }}</p>
			</div>
			<button type="button" class="secondary" :disabled="!reachable" @click="modal = 'edit'">
				{{ m.profile_edit_action() }}
			</button>
		</div>
		<div>
			<h2 class="text-section">{{ m.signin_title() }}</h2>
			<p class="hint">{{ m.signin_description() }}</p>
		</div>
		<p v-if="!reachable" role="status">{{ m.offline_action_hint() }}</p>
		<fieldset class="panel divide-y" :disabled="!reachable">
			<div class="menu-row">
				<Mail aria-hidden="true" />
				<div class="min-w-0 flex-1">
					{{ m.email_label() }}
					<p class="hint wrap-anywhere">{{ user.email ?? m.signin_email_missing() }}</p>
				</div>
				<button type="button" class="secondary" @click="modal = 'email'">
					{{ user.email ? m.common_change() : m.common_add() }}
				</button>
			</div>
			<div class="menu-row flex-wrap">
				<LockKeyhole aria-hidden="true" />
				<div class="min-w-20 flex-1">
					{{ m.password_label() }}
					<p class="hint">
						{{
							!user.email
								? m.error_user_has_no_email()
								: user.hasPassword
									? m.signin_password_set()
									: m.status_not_set()
						}}
					</p>
				</div>
				<button type="button" class="secondary" :disabled="!user.email" @click="modal = 'password'">
					{{ user.hasPassword ? m.password_change_action() : m.password_set_action() }}
				</button>
			</div>
			<SocialConnections :user @saved="saved" />
		</fieldset>
		<template v-if="!user.recentlyAuthenticated"
			><p class="hint">{{ m.error_reauthentication_required() }}</p>
			<button type="button" class="secondary" :disabled="!reachable" @click="signOut(true)">
				{{ m.signin_again() }}
			</button></template
		>
		<DialogRoot :open="!!modal && reachable" @update:open="modal = undefined">
			<DialogContent :title :description="title">
				<EditProfile v-if="modal === 'edit'" :user @saved="saved" />
				<ChangeEmail v-if="modal === 'email'" :current="user.email" @saved="saved" />
				<ChangePassword v-if="modal === 'password'" :user @saved="saved" />
			</DialogContent>
		</DialogRoot>
	</div>
</template>
