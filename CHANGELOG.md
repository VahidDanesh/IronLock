# Changelog

All notable changes to IronLock are documented here. Unreleased changes stay under **Unreleased** until a version bump is requested.

## Unreleased

## 1.13.0 - 2026-12-27

- Replaced `Previous / Next` list pagination with inner scrollbars across Usage, Profiles, Analytics, Timer, Timer history, Category breakdown, and Dashboard Quick presets.
- Added live search inside Profiles (`Desktop apps`, `Websites`, `Exceptions`).
- Grouped `< 60 s` Usage entries into an `Others` row (search still checks all items).
- Added `Cap` badges in Usage and top today drivers on Schedule daily cap cards (from local Usage totals).
- Added search icons to Profiles and Usage search fields, real/preset app icons in Profiles and Usage, and an inner scrollbar on Dashboard Quick presets (replacing the show/hide toggle).
- Fixed Quick presets drag-reorder stuttering by animating only affected rows from their current position, removing `DropShadowEffect`, and adding edge auto-scroll when dragging inside the list.
- Added offline preset brand logos to Profiles **Websites** and **Exceptions** rows (including path rules).
- Removed unofficial Telegram clients (`Unigram.exe`, `Kotatogram.exe`) from the Telegram preset.

## 1.12.0 - 2026-12-27

- Added **YouTube videos** preset (off by default, placed immediately after **YouTube Shorts only**) blocking `youtube.com`, `www.youtube.com`, `m.youtube.com`, and `youtu.be`.
- Fixed `HostsFileEnforcer.Replace` flattening inherited ACL flags to explicit rules when replacing an unprotected `hosts` file.
- Added `IronLock-dev-installer` artifact upload to CI (`ci.yml`) for testing unreleased builds from `main` without bumping versions.
- Added tag-triggered release workflow (`release.yml`) for automated `v*` GitHub releases.
- Added `AGENTS.md` documenting the trunk-based development, dogfooding, and release-batching workflow.

## 1.11.2 - 2026-12-27

- Fixed light-theme contrast on the **Standard** lock hint and timer ring status label (`TierTextColor`).
- Cached installed app scans inside `InstalledAppScanner.EnrichAll` and released `WScript.Shell` COM objects.
- Guarded `Challenge()` against locks expiring mid-request, stopped `StartDialog` from aborting on protected profile enrichment, and fixed suggestion visibility on the **Exceptions** tab.
- Streamed update downloads directly to disk with `SHA256.HashDataAsync` and cleaned up bad/partial files on error or hash mismatch.
- Surfaced non-empty `Health` errors via toast when minimized to tray, and displayed both **App & Service** versions in Settings (warning on mismatch).
- Unified versioning in `Directory.Build.props` (enforced by unit test), added GitHub Actions CI, `.gitattributes`, pluralized rule counts, and `AutomationProperties.Name = "Profile"` on the profile picker.

## 1.11.1 - 2026-12-27

- Fixed Chrome keeping `URLBlocklist` active after a lock ended by serializing forced `RefreshPolicyEx(true, RP_FORCE)` refreshes and broadcasting `WM_SETTINGCHANGE("Policy")` from the interactive user session.
- Added retry backoff on transient `hosts` file sharing violations (`ERROR_SHARING_VIOLATION` / `ERROR_LOCK_VIOLATION`).
- Ensured study-mode leftover cleanup runs even if another browser hits a policy conflict.
- Fixed subdomain exclusion for `hosts` exceptions, expanded common `hosts` prefixes, stopped generating `www.www.` entries, accepted valid URL ports in `DomainNormalizer`, and suggested bare domains for `www.` pastes.
- Expanded `BrowserTabSweeper` to all 18 supported browsers, reused `BrowserSupport.AddressBar`, added `ComboBox` and fullscreen `Document` fallback, closed blocked single-tab windows, and re-verified live state before closing tabs.

## 1.11.0 - 2026-12-26

- Cleared leftover study-mode browser block-all rules and the IronLock hosts section when no study lock is active.
- Added one 5-minute weekly break to **Freeze** locks (resetting Monday local time).
- Renamed **Heavy** to **Hard lock** and **Frozen** to **Freeze** with clearer UI labels and color accents.
