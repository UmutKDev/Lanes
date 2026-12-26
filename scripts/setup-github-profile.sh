#!/usr/bin/env bash
# One-time GitHub settings that help people find Lanes: description, website,
# topics, Discussions and GitHub Pages (source: GitHub Actions). Run it once
# from any folder on a machine where `gh` is signed in as the repo owner:
#
#   ./scripts/setup-github-profile.sh
#
# The social preview image cannot be set through the API. Upload
# site/assets/social-preview.png by hand: Settings > General > Social preview.
set -euo pipefail
repo="UmutKDev/Lanes"

gh api -X PATCH "repos/$repo" \
  -f description="Run multiple Claude accounts side by side on macOS and Windows. Each account gets its own Claude window, folder, Dock icon and Claude Code sessions. Free and open source." \
  -f homepage="https://umutkdev.github.io/Lanes/" \
  -F has_discussions=true \
  --jq '"description and website set, discussions: \(.has_discussions)"'

topics=(claude claude-ai claude-code claude-desktop anthropic multiple-accounts account-switcher
        macos macos-app menu-bar-app swift swiftui windows wpf browser-extension safari-extension
        productivity ai-tools developer-tools open-source)
args=()
for t in "${topics[@]}"; do args+=(-f "names[]=$t"); done
gh api -X PUT "repos/$repo/topics" "${args[@]}" --jq '"topics: \(.names | join(", "))"'

if gh api "repos/$repo/pages" >/dev/null 2>&1; then
  gh api -X PUT "repos/$repo/pages" -f build_type=workflow >/dev/null
  echo "GitHub Pages already on, source set to GitHub Actions"
else
  gh api -X POST "repos/$repo/pages" -f build_type=workflow --jq '"GitHub Pages on: \(.html_url)"'
fi

# Publish the site now instead of waiting for the next change under site/.
gh workflow run pages.yml --repo "$repo" --ref main && echo "Pages workflow started"
echo "Last step by hand: Settings > General > Social preview > upload site/assets/social-preview.png"
