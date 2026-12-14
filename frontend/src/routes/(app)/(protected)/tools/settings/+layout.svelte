<script lang="ts">
	import type { LayoutProps } from './$types';

	import EventTimeEditor from '../components/EventTimeEditor.svelte';

	let { children }: LayoutProps = $props();
</script>

<EventTimeEditor {children} />
