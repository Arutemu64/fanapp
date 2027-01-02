<script setup lang="ts">
import { useRoute } from 'vue-router';

import type { GetVotingStatusResponse } from '#lib/api/generated/index.js';

import { m } from '#lib/paraglide/messages.js';
defineProps<{ state?: GetVotingStatusResponse }>();
const route = useRoute();
</script>

<template>
	<div v-if="state && state.status !== 'open'" role="status" class="rounded-xl border bg-muted p-4">
		<template v-if="state.status === 'no_ticket'"
			>{{ m.voting_card_link_ticket() }}
			<RouterLink class="quiet" to="/profile/ticket">{{
				m.ticket_link_action()
			}}</RouterLink></template
		>
		<template v-else-if="state.status === 'not_authenticated'"
			>{{ m.voting_status_login() }}
			<RouterLink class="quiet" :to="{ name: 'login', query: { next: route.fullPath } }">{{
				m.common_login()
			}}</RouterLink></template
		>
		<template v-else>{{ m.error_voting_closed() }}</template>
	</div>
</template>
