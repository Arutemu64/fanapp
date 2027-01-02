<script setup lang="ts">
import { List } from '@lucide/vue';
import { DialogRoot as Dialog, DialogClose, DialogTrigger } from 'reka-ui';
import { RouterLink } from 'vue-router';

import { m } from '#lib/paraglide/messages.js';

import DialogContent from '../components/ui/DialogContent.vue';
import { articles } from './articles';
</script>

<template>
	<Dialog>
		<DialogTrigger
			class="mt-3 inline-flex min-h-11 items-center gap-2 rounded-full border px-4 text-sm font-medium hover:bg-accent"
		>
			<List class="size-5" aria-hidden="true" />{{ m.guide_contents() }}
		</DialogTrigger>
		<DialogContent :title="m.guide_contents()" :description="m.guide_choose()">
			<DialogClose v-for="article in articles" :key="article.slug" as-child>
				<RouterLink
					:to="{ name: 'guide', params: { slug: article.slug } }"
					class="flex min-h-12 items-center gap-3 rounded-lg px-3 py-2 hover:bg-muted aria-[current=page]:bg-accent aria-[current=page]:font-semibold"
				>
					<component :is="article.icon" aria-hidden="true" class="size-5 shrink-0" />{{
						article.title
					}}
				</RouterLink>
			</DialogClose>
		</DialogContent>
	</Dialog>
</template>
