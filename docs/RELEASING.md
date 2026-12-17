# Making a release

Releases are git tags `v{version}` on `main`. CI builds, tests and then publishes the images
`ghcr.io/<owner>/onlineshop-api` and `onlineshop-web` with the tags `{version}`, `{major}.{minor}` and `latest`
(a pre-release such as `1.1.0-rc.1` gets only its own tag and never moves `latest`). Every push to `main` is
published as `main` and as its commit id, for testing only.

## Steps

1. **Choose the version** ([Semantic Versioning](https://semver.org/)):
   - patch (1.0.1): fixes only;
   - minor (1.1.0): new features; migrations apply by themselves on start;
   - major (2.0.0): the operator must act (a changed `.env` value, a manual step). Avoid it where a default works.
2. **On a branch:**
   - add the section to [CHANGELOG.md](../CHANGELOG.md), with upgrade notes when an operator must change anything;
   - set the version in `Directory.Build.props` (`<Version>`) and in `apps/web` (`npm version 1.1.0 --no-git-tag-version`,
     which also updates `package-lock.json`);
   - if `deploy/.env.example` changed, say so in the upgrade notes and update the sysadmin guides.
3. **Merge** the pull request once CI is green (including the `compose` job: the real stack, update and restore).
4. **Tag `main`** and push the tag:

   ```bash
   git switch main && git pull
   git tag -a v1.1.0 -m "OnlineShop 1.1.0"
   git push origin v1.1.0
   ```

   CI refuses the tag if it differs from `Directory.Build.props` or `package.json`.
5. **GitHub release:** create it from the tag with the changelog section as its text.
6. **Shops:** each operator sets `IMAGE_TAG` to the new version in `deploy/.env` and runs `bash deploy/update.sh`
   ([system administrator's guide](sysadmin-guide/en.md#6-updates)). Iran: mirror the images to the registry the shops
   there use first.

## If a release is broken

Never move or delete a published tag: shops may already run it. Fix forward with a patch release. A shop that updated
can go back with the `…-pre-update` backup set that `update.sh` made (`deploy/restore.sh`), which also starts the
previous images again.
