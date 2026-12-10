# Credits and notices

Playnite Free Game Claimer is released under GPL-3.0-only. See LICENSE for the complete GPL text.

- **spin311 and contributors**, [Free Game Claimer](https://github.com/spin311/epic-free-games-claim), GPL-3.0. The IndieGala catalog selectors and product ID extraction were adapted to C# on 2026-12-10 from [indieGalaGiveaway.ts](https://github.com/spin311/epic-free-games-claim/blob/main/wxt-dev-wxt/entrypoints/utils/indieGalaGiveaway.ts) (blob `bcbda4673bbfb8257bcf5217af0d1fd446a19791`). This version uses a Playnite-native panel and restricts IndieGala to discovery and manual claims. [Original GPL notice](https://github.com/spin311/epic-free-games-claim/blob/main/LICENSE).
- **Timothy Zenner (epidemicz)**, [FreeGameNotifications](https://github.com/epidemicz/FreeGameNotifications), MIT. The Epic feed and product-link fallback in [EpicGamesWebApi.cs](https://github.com/epidemicz/FreeGameNotifications/blob/master/source/EpicGamesWebApi.cs) informed the C# implementation on 2026-12-10. This version adds dated promotional windows, store offer IDs, region, DLC filtering and a persistent history. The upstream MIT license is reproduced below.
- **SmailDot and contributors**, [FreeKeep-for-Steam](https://github.com/SmailDot/FreeKeep-for-Steam/blob/main/docs/ARCHITECTURE.md). Reference for Steam's limited promotional packages and web endpoints, and GOG's public sections schema. The plugin implements those protocols independently.
- **Playnite contributors**, [Playnite SDK](https://api.playnite.link/docs/). The package relies on the SDK, Newtonsoft.Json and AngleSharp supplied by Playnite.

- In version 0.2.0, the Luna query, offer-to-destination mappings, claim and code-field selectors, store sign-in indicators, GOG giveaway confirmation, and IndieGala claim request were adapted on 2026-12-10 from spin311's [primeGamingApi.ts](https://github.com/spin311/epic-free-games-claim/blob/main/wxt-dev-wxt/entrypoints/utils/primeGamingApi.ts), [primeGamingGiveaway.ts](https://github.com/spin311/epic-free-games-claim/blob/main/wxt-dev-wxt/entrypoints/utils/primeGamingGiveaway.ts), [gogGiveaway.ts](https://github.com/spin311/epic-free-games-claim/blob/main/wxt-dev-wxt/entrypoints/utils/gogGiveaway.ts), [indieGalaGiveaway.ts](https://github.com/spin311/epic-free-games-claim/blob/main/wxt-dev-wxt/entrypoints/utils/indieGalaGiveaway.ts) and [epicPageState.ts](https://github.com/spin311/epic-free-games-claim/blob/main/wxt-dev-wxt/entrypoints/utils/epicPageState.ts). Playnite uses its own browser session, keeps pending codes protected by Windows DPAPI, and offers manual redemption. The upstream GPL notice linked above applies to the adaptations.

## Original FreeGameNotifications notice

MIT License

Copyright (c) 2023 Timothy Zenner

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

