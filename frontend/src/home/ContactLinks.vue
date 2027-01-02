<script setup lang="ts">
import { Globe, Mail, MessageCircle } from '@lucide/vue';
import Telegram from '~icons/simple-icons/telegram';
import Vk from '~icons/simple-icons/vk';

import { m } from '#lib/paraglide/messages.js';
import { trackEvent } from '#lib/services/analytics.js';
const contacts = [
	{ href: 'https://fancom.info/', target: 'site', label: m.guide_website, icon: Globe },
	{ href: 'https://vk.com/ffest_nn', target: 'vk', label: m.guide_vk, icon: Vk },
	{
		href: 'https://t.me/fanfan_fest_news',
		target: 'telegram',
		label: m.guide_telegram,
		icon: Telegram
	},
	{ href: 'https://max.ru/ffest_nn', target: 'max', label: m.guide_max, icon: MessageCircle },
	{ href: 'mailto:' + m.guide_email(), target: 'email', label: m.guide_email, icon: Mail }
] as const;
</script>

<template>
	<section aria-labelledby="contacts" class="flex flex-col gap-3">
		<h2 id="contacts" class="px-1 text-section">{{ m.guide_contacts_heading() }}</h2>
		<ul class="flex flex-wrap gap-2">
			<li v-for="contact in contacts" :key="contact.target">
				<a
					:href="contact.href"
					:target="contact.target === 'email' ? undefined : '_blank'"
					rel="noopener noreferrer"
					class="inline-flex min-h-11 items-center gap-2 rounded-full border px-3 text-sm font-medium hover:bg-accent"
					@click="trackEvent('outbound-link', { target: contact.target })"
				>
					<component :is="contact.icon" class="size-4" aria-hidden="true" />
					{{ contact.label() }}
					<span v-if="contact.target !== 'email'" class="sr-only"
						>({{ m.guide_opens_in_new_tab() }})</span
					>
				</a>
			</li>
		</ul>
	</section>
</template>
