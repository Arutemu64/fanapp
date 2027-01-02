<script setup lang="ts">
import {
	Bell,
	ChevronRight,
	MessageSquare,
	Palette,
	Ticket,
	Trophy,
	UserRound,
	Wrench
} from '@lucide/vue';
import { Download, RotateCw } from '@lucide/vue';
import { useQuery } from '@tanstack/vue-query';
import { useAsyncState, useColorMode, useTitle } from '@vueuse/core';
import { storeToRefs } from 'pinia';
import { DialogClose, DialogRoot, DialogTrigger } from 'reka-ui';
import { computed } from 'vue';

import {
	getPublicConfigOptions,
	getQuestOptions
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { toolsFor } from '#lib/data/tools.js';
import { m } from '#lib/paraglide/messages.js';
import { useInstall } from '#lib/services/install.js';
import { getDevicePushState } from '#lib/services/pushDevice.js';
import { useUpdates } from '#lib/services/updates.js';
import { useSessionStore } from '#lib/stores/session.js';
import { getAvatarDataUri } from '#lib/utils/avatar.js';
import { getRoleLabel, hasMessengerNotifications } from '#lib/utils/users.js';

import DialogContent from '../components/ui/DialogContent.vue';
import ProfileFooter from '../profile/ProfileFooter.vue';
const { available, apply } = useUpdates();
const { available: canInstall, install } = useInstall();
useTitle(m.document_title({ title: m.nav_profile() }));
const session = useSessionStore();
const { user } = storeToRefs(session);
const { signOut } = session;
const { data: config } = useQuery(getPublicConfigOptions());
const questEnabled = computed(() => !!user.value && !!config.value?.questEnabled);
const { data: quest } = useQuery({ ...getQuestOptions(), enabled: questEnabled });
const { store: theme } = useColorMode({ storageKey: 'fanfan-vue:theme' });
const { state: device } = useAsyncState(() => getDevicePushState(), 'unknown' as const);
const showTools = computed(() => toolsFor(user.value, config.value).length > 0);
</script>
<template>
	<div class="mx-auto max-w-2xl space-y-4">
		<button v-if="available" type="button" class="menu-row panel text-primary" @click="apply()">
			<RotateCw aria-hidden="true" />
			<div>
				{{ m.profile_update_app() }}
				<p class="hint">{{ m.profile_update_app_description() }}</p>
			</div>
		</button>
		<RouterLink v-if="user" to="/profile/account" class="menu-row panel hover:bg-accent">
			<img :src="getAvatarDataUri(user.avatarSeed)" alt="" class="size-12 rounded-full bg-muted" />
			<div class="min-w-0 flex-1 wrap-anywhere">
				<strong>@{{ user.username }}</strong>
				<p class="hint">
					{{ m.profile_menu_account_description({ role: getRoleLabel(user.role) }) }}
				</p>
			</div>
			<ChevronRight aria-hidden="true" />
		</RouterLink>
		<RouterLink
			v-else
			:to="{ name: 'login', query: { next: '/profile' } }"
			class="menu-row panel hover:bg-accent"
		>
			<UserRound aria-hidden="true" />
			<div class="flex-1">
				<strong>{{ m.common_login() }}</strong>
				<p class="hint">{{ m.profile_login_description() }}</p>
			</div>
			<ChevronRight aria-hidden="true" />
		</RouterLink>
		<template v-if="user">
			<RouterLink v-if="questEnabled" class="menu-row panel min-w-0" to="/profile/quest"
				><Trophy aria-hidden="true" />{{ m.quest_title()
				}}<span v-if="quest" class="hint ml-auto">{{
					m.quest_points({ count: quest.points })
				}}</span></RouterLink
			>
			<div class="panel divide-y">
				<RouterLink class="menu-row" to="/profile/ticket"
					><Ticket aria-hidden="true" />{{ m.ticket_title()
					}}<span class="hint ml-auto">{{
						user.ticket ? m.ticket_status_linked() : m.ticket_status_not_linked()
					}}</span></RouterLink
				>
				<RouterLink class="menu-row" to="/profile/notifications"
					><Bell aria-hidden="true" />{{ m.notifications_title()
					}}<span class="hint ml-auto">{{
						device === 'on' || hasMessengerNotifications(user, config?.deployment?.notifications)
							? m.notifications_status_on()
							: m.notifications_status_off()
					}}</span></RouterLink
				>
			</div>
			<div class="panel divide-y">
				<RouterLink class="menu-row" to="/feedback"
					><MessageSquare aria-hidden="true" />{{ m.feedback_title() }}</RouterLink
				>
				<RouterLink v-if="showTools" class="menu-row" to="/tools"
					><Wrench aria-hidden="true" />{{ m.tools_title() }}</RouterLink
				>
			</div>
		</template>
		<button v-if="canInstall" type="button" class="menu-row panel" @click="install">
			<Download aria-hidden="true" />
			<div>
				{{ m.install_title() }}
				<p class="hint">{{ m.profile_install_description() }}</p>
			</div>
		</button>
		<label class="menu-row panel min-w-0"
			><Palette aria-hidden="true" />{{ m.profile_theme() }}
			<select
				v-model="theme"
				class="ml-auto min-h-11 rounded-lg bg-muted px-3"
				:aria-label="m.theme_aria_label()"
			>
				<option value="auto">{{ m.theme_auto() }}</option>
				<option value="light">{{ m.theme_light() }}</option>
				<option value="dark">{{ m.theme_dark() }}</option>
			</select></label
		>
		<DialogRoot v-if="user"
			><DialogTrigger class="secondary w-full text-destructive">{{
				m.logout_action()
			}}</DialogTrigger>
			<DialogContent
				:title="m.logout_confirm_title()"
				:description="m.logout_confirm_description()"
			>
				<p class="hint">{{ m.logout_confirm_description() }}</p>
				<div class="mt-4 flex justify-end gap-3">
					<DialogClose class="secondary">{{ m.common_cancel() }}</DialogClose><button
						type="button"
						class="action"
						@click="signOut()"
					>
						{{ m.logout_action() }}
					</button>
				</div>
			</DialogContent></DialogRoot
		>
		<ProfileFooter />
	</div>
</template>
