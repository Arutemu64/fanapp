import { listSyncSourcesOptions } from '#lib/api/generated/@tanstack/svelte-query.gen.js';
import { requireTool } from '#lib/data/tools.js';
import { m } from '#lib/paraglide/messages.js';

import type { PageLoad } from './$types';

export const load: PageLoad = async ({ parent }) => {
	const { queryClient, toolConfig, user } = await parent();

	requireTool('sync', user, toolConfig);

	void queryClient.query(listSyncSourcesOptions()).catch(() => {});

	return {
		title: m.tool_sync()
	};
};
