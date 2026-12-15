import { execFileSync } from 'node:child_process';

const generated = 'src/lib/api/generated';
const changes = execFileSync(
	'git',
	['status', '--porcelain', '--untracked-files=all', '--', generated],
	{ encoding: 'utf8' }
);

if (changes.length > 0) {
	console.error(
		'Generated API client changed. Run just frontend-generate-api and commit the output.'
	);
	console.error(changes.trimEnd());
	execFileSync('git', ['diff', 'HEAD', '--', generated], { stdio: 'inherit' });
	process.exitCode = 1;
}
