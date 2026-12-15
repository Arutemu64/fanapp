# FAN FAN licensing notices

The [MIT License](LICENSE) covers the source code. The following exclusions apply.

## Festival branding and artwork

The festival owns the FAN FAN name, logo, maps, and event photography.
This repository grants no permission to reuse them. The event photo shows
identifiable attendees who consented to a festival photo. Their consent
does not cover redistribution under the MIT License.

Replace the following assets when [adapting the app for another event](docs/deployment.md#reusing-this-for-another-event).

- `backend/src/fanfan/common/static/logo.png`
- `frontend/static/icons/`
- `frontend/static/favicon.ico` and `frontend/static/og-image.png`
- `frontend/src/lib/data/maps.ts` (floor plans traced from the festival's maps)
- `frontend/src/routes/(app)/components/home/main.webp`
- `docs/assets/readme-header.webp`
- `docs/assets/readme-gallery/`

## Third-party agent skills

The vendored skills in [`.agents/skills/`](.agents/skills/) retain their
upstream licenses and copyrights. [`skills-lock.json`](skills-lock.json)
identifies the source repository for each skill.
