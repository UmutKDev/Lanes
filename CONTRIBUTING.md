# Contributing to Lanes

Thanks for helping. Bug reports, ideas and pull requests are all welcome, in English or Turkish.

## Reporting a bug

1. In Lanes, open **Settings > Advanced > Prepare Diagnostics**. The report is copied to the clipboard. Account names are replaced with "Account 1, Account 2" and your home folder shows as "~".
2. [Open a bug report](https://github.com/UmutKDev/Lanes/issues/new/choose), paste the report and describe what you did and what you expected.

Please never paste sign-in codes, tokens or the contents of Claude's data folders.

## Working on the code

- **macOS app:** macOS 26 or later, Xcode 26 or 27 and XcodeGen. Run `make open`. Logic that does not need AppKit belongs in `Packages/LanesCore`, which has tests (`make core-test`) and also builds on Linux.
- **Browser extension:** the web code lives in `LanesSafari/Resources` and is shared with Chrome and Edge. Tests: `node --test LanesSafari/Tests/*.test.js` and `node LanesChrome/tools/e2e-test.js`.
- **Windows app:** .NET 10 SDK. See [LanesWindows/README.md](LanesWindows/README.md).
- **Website and demo video:** `site/` is published to GitHub Pages on every push to `main`. The demo video, README image and social preview are rendered from `marketing/promo` with `node marketing/promo/render.mjs` (needs Playwright and ffmpeg).

## Pull requests

- Keep a pull request to one change, and describe what it changes for the user.
- Add or update tests in `LanesCore` when you change logic there.
- User-facing text lives in `Lanes/Localizable.xcstrings` with Turkish and English.
- Lanes must never read, store or move credentials, cookies or Keychain entries of the Claude app. Changes that touch what Lanes reads, writes or sends also update the in-app Privacy page and the Privacy section of the README.

By contributing you agree that your contribution is released under the [MIT license](LICENSE).
