import { requireTool } from '#lib/data/tools.js';
import { m } from '#lib/paraglide/messages.js';

import type { PageLoad } from './$types';

export const load: PageLoad = async ({ parent }) => {
	const { toolConfig, user } = await parent();

	requireTool('feedback', user, toolConfig);

	return {
		title: m.tool_feedback()
	};
};
