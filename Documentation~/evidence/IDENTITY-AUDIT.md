# Identity audit: GetInstanceID, GetHashCode and EntityId (2027-01-01)

Evidence record for plan `s41-gameobject-cap`, task `g12-docs-cap-audit`, subtask `s2-identity-audit`.

## Why

Unity 6 deprecates `Object.GetInstanceID()` in favour of `EntityId`. On Unity 6000.6 the call is an error (`CS0619`, "Use GetEntityId instead"). A Unity object id is also unsafe as a key that is stored, sent over the network or kept across sessions. A pooled view is reused by a different entity after a despawn, so an object identity says nothing about which entity an event meant. The Netcode identity rule is: key on the server entity id string, nothing else (see `Documentation~/GAMEOBJECTS.md` and `Documentation~/decisions/0001-presentation-contract.md`).

This audit checks that no package and no client code breaks that rule.

## Result in one paragraph

No audited code calls `GetInstanceID()` or `GetEntityId()`. No code uses a Unity object id, or a `GetHashCode` value, as a persistent, network or cross-session key. Every `GetHashCode` hit is an override that is consistent with its `Equals` and is used only for in-memory dictionaries and sets. Verdicts: 0 fix, 1 ticket (a tooling doc snippet, not compiled code), all other hits safe. No Netcode code fix is needed.

## What was audited

| Repo | Package or app | Commit audited | Scope |
|---|---|---|---|
| Netcode | `com.cuvara.netcode` 0.x (this branch) | `7f248ad253d9ca5fbb4e07b5a2b053182e446e05` | `Runtime/`, `Tests/`, `Samples~/`, `Tests~/` |
| UnityDots | `com.cuvara.dots` (tag `v0.36.0`, main HEAD) | `d8ab6a16403fb27b9aa98c26c8fc5009514033d8` | whole repository |
| UIToolkit | `com.cuvara.uitoolkit` (`v0.14.1` plus 3 commits, main HEAD) | `9ddcdea23e2e7e8f1d6cac345ba9b1567f265173` | whole repository |
| IndieRPGMMOAdventure | Unity client (branch `test/measure/s41-gameobject-cap`) | `a0ba4051bab89f0fa7d3e617449e03c21d6c97ce` | `Assets/**/*.cs` |

Exclusions:

- Only files tracked by git at the commit were searched (`git grep <commit>`). `Library/`, `PackageCache/` and other untracked folders are therefore out of scope.
- Client: third-party packages live under `Packages/` and are not in `Assets/`. Client `Assets/Plugins/NuGet` has 0 tracked `.cs` files. So no `Assets/` path needed an extra exclusion.
- Netcode: the binary plugins `Runtime/Plugins/BouncyCastle.Cryptography.dll` and `Runtime/Plugins/Google.Protobuf.dll` match `GetHashCode` as binary. They are third-party and are not audited.
- `.meta` files: the pattern `instanceID` matches the YAML null reference `icon: {instanceID: 0}`. Count of those lines: Netcode 59, UnityDots 11, UIToolkit 218, client 35. All are the null value `0`. No `.meta` or asset file at any of the four commits holds a non-zero `instanceID` (`instanceID: [1-9-]` returns 0 lines in each repo). Verdict: safe.

## Reproduce

Run each command from the root of the named repo. Each command reads the tracked tree at the commit above, so a dirty working tree does not change the result.

```sh
# Netcode (commit 7f248ad)
git grep -nE 'GetInstanceID|GetHashCode|GetEntityId|InstanceID|instanceID|EntityId' 7f248ad -- Runtime Tests Samples~ Tests~ ':!*.meta'
git grep -nE 'Dictionary<(GameObject|Transform|Component|MonoBehaviour|UnityEngine\.Object|NetworkEntity|Object)[ ,]|HashSet<(GameObject|Transform|Component|NetworkEntity|UnityEngine\.Object|Object)>|RuntimeHelpers\.GetHashCode|ReferenceEquals|ConditionalWeakTable|IEqualityComparer' 7f248ad -- Runtime Tests Samples~ Tests~ ':!*.meta' ':!Runtime/Protocol/Generated/*'

# UnityDots (commit d8ab6a1)
git grep -nE 'GetInstanceID|GetHashCode|GetEntityId|InstanceID|EntityId|RuntimeHelpers|GetInstanceId' d8ab6a1 -- ':!*.meta' ':!*.dll'
git grep -nE 'Dictionary<(GameObject|Transform|Entity)[ ,>]|HashSet<(GameObject|Entity)>|NativeParallelHashMap<Entity|NativeHashMap<Entity' d8ab6a1 -- '*.cs'

# UIToolkit (commit 9ddcdea)
git grep -nE 'GetInstanceID|GetHashCode|GetEntityId|InstanceID|EntityId|RuntimeHelpers|GetInstanceId' 9ddcdea -- ':!*.meta' ':!*.dll'
git grep -nE 'ReferenceEquals|Dictionary<(GameObject|VisualElement)|HashSet<VisualElement>' 9ddcdea -- '*.cs'

# Client (commit a0ba405)
git grep -nE 'GetInstanceID|GetHashCode|InstanceID|GetEntityId|EntityId|InstanceId|instanceID' a0ba405 -- 'Assets/*.cs'
git grep -nE 'Dictionary<(GameObject|Transform|Component|MonoBehaviour|Object|UnityEngine\.Object|NetworkEntity|VisualElement)[ ,>]|HashSet<(GameObject|Transform|Component|NetworkEntity|VisualElement)>|RuntimeHelpers|ConditionalWeakTable|GetEntityId|EntityId\.' a0ba405 -- 'Assets/*.cs'
git grep -nE 'GetInstanceID' a0ba405            # whole repo, to catch tooling files outside Assets/

# All four repos: any non-zero serialized instanceID
git grep -nE 'instanceID: [1-9-]' <commit>
```

The pattern `EntityId` and `InstanceId` (client) match string ids from the server and the inventory (see below). They are in the list so the audit shows they are not Unity object ids.

## Verdict key

- **safe**: the value is not a Unity object id, or it is a per-session in-memory key that is never stored, sent or kept across sessions.
- **fix**: a change is needed and is inside this task's paths.
- **ticket**: a change or a follow-up is needed that this task cannot make. The run lead owns the ticket. No ClickUp write was made.

## Netcode (`7f248ad`)

`GetInstanceID`, `GetEntityId`, `InstanceID` calls in code: 0. `EntityId` of Unity's type: 0.

| Path:line | Code | What the value is used for | Verdict |
|---|---|---|---|
| `Runtime/GameObjects/Entities/NetworkEntityRegistry.cs:12` | `/// Never key on <c>GetInstanceID</c> or an object hash` (XML comment) | A warning in the docs. The registry key is the server entity id string, compared ordinally (`Dictionary<string, NetworkEntity>` with `StringComparer.Ordinal`, lines 17 and 18). | safe (comment only, and it states the rule) |
| `Runtime/GameObjects/Pooling/ViewPrefabKey.cs:71,75,76` | `GetHashCode()` of `EntityType` and `ContentId` strings, combined with `* 397 ^` | Hash for the prefab lookup key of `GameObjectViewPool` (pool keyed by `ViewPrefabKey`). `Equals` (line 63) compares the same two strings ordinally. | safe (hash is consistent with `Equals`, in-memory only, never stored or sent) |
| `Runtime/Social/Chat/ChatChannelId.cs:79,80` | `unchecked(((int)Kind * 397) ^ StringComparer.Ordinal.GetHashCode(Target))` | Hash for a chat channel key in the in-memory chat service. `Equals` compares `Kind` and `Target` ordinally. | safe (consistent with `Equals`, in-memory only) |
| `Runtime/Protocol/Generated/Wire.cs` (25 overrides at lines 505, 748, 1021, 1383, 1807, 2213, 2584, 3160, 4209, 4919, 5193, 5670, 6178, 6489, 6677, 6887, 7183, 7469, 7696, 7911, 8137, 8354, 8580, 8789, 9097; 161 lines in total match `GetHashCode`) | `public override int GetHashCode()` generated by `protoc` | Value equality of wire messages. Not used as an id. | safe (generated code, consistent with the generated `Equals`) |
| `Tests/Editor/GameObjects/Pooling/ViewPrefabKeyTests.cs:23,56` | `Assert.AreEqual(a.GetHashCode(), b.GetHashCode())` | Test that equal keys have equal hashes. | safe (test) |
| `Tests/Editor/Social/Chat/ChatChannelIdTests.cs:115,139` | `a.GetHashCode()`, `unset.GetHashCode()` | Test of the hash contract and a no-throw check. | safe (test) |

`EntityId` string hits (not a Unity type). 23 lines in 9 files: `Runtime/GameObjects/Projectiles/PredictedProjectileEnd.cs:22,38`, `Runtime/Presentation/Projectiles/PredictedProjectileTracker.cs:37,75,86,102,114,130`, `Samples~/ActionLatchProbe/Scripts/ActionLatchModel.cs:28,111,136`, `Samples~/GameObjectStarter/Scripts/StarterNameplate.cs:48`, `Tests/Editor/ClientExecutedGoldenVectorTests.cs:388`, `Tests/Editor/GameEventAndActionSeqTests.cs:196`, `Tests/Editor/GameObjects/Projectiles/PredictedProjectileViewsTests.cs:146,161,185,192,207,338`, `Tests/Runtime/GameObjects/GameObjectViewPoolPlayModeTests.cs:135`, `Tests~/Headless/Presentation/Projectiles/PredictedProjectileTrackerTests.cs:62,79`. Each one is the server entity id as a `string` (or a test name). Verdict: safe. This is the identity the rule asks for.

Object-identity checks and object-keyed collections (found by the second grep; no id or hash is taken):

| Path:line | Code | Use | Verdict |
|---|---|---|---|
| `Runtime/GameObjects/Entities/NetworkAnimatorBridge.cs:243` | `ReferenceEquals(_cachedAnimator, animator)` and `ReferenceEquals(_cachedController, controller)` | Skip a rebuild when the same animator and controller are bound again. | safe (reference check, per instance) |
| `Runtime/GameObjects/Pooling/GameObjectViewPool.cs:243,591` | `ReferenceEquals(winner, entry)`, `ReferenceEquals(_all[index], record)` | Guard against a stale library entry or pool record. | safe (reference check, in-memory) |
| `Runtime/Presentation/SessionBoundary.cs:28` | `ReferenceEquals(session, this.last)` | Detect a new session object. | safe |
| `Runtime/SocialNakama/Core/Chat/NakamaChatService.cs:294` | `ReferenceEquals(current, state)` | Ignore a result for an old channel state. | safe |
| `Runtime/SocialNakama/Core/Connection/NakamaSocialConnection.cs:366,377,390` | `ReferenceEquals(_operation, operation)` | Ignore a result for an old connect operation. | safe |
| `Runtime/SocialNakama/Core/Matchmaking/NakamaMatchmakingService.cs:231` | `ReferenceEquals(_currentTicket, ticket)` | Ignore a result for an old ticket. | safe |
| `Samples~/ImportanceIntervalProbe/Scripts/ImportanceIntervalModel.cs:188` | `ReferenceEquals(e, observer)` | Sample: skip the observer itself. | safe |
| `Samples~/ReconnectPolicyDemo/Scripts/ReconnectPolicyDemoBootstrap.cs:202` | `ReferenceEquals(resolvedFactory, _chaos)` | Sample: check if the chaos wrapper is active. | safe |
| `Tests/Editor/TransportReadPumpTests.cs:159` | `ReferenceEquals(_target, _header)` | Test buffer fake. | safe (test) |
| `Tests/Editor/GameObjects/Entities/EntityTestRig.cs:73` | `Dictionary<NetworkEntity, EntityRecorder> Recorders` | Test rig: records events per live view. | safe (test, per-test, object key by reference) |
| `Tests/Editor/GameObjects/Projectiles/PredictedProjectileViewsTests.cs:300` | `HashSet<GameObject>` | Test: count distinct pooled instances. | safe (test) |

Netcode count: 0 fix, 0 ticket, all hits safe.

## UnityDots (`d8ab6a1`, tag `v0.36.0`)

`GetInstanceID` / `GetEntityId` calls: 0. Unity's `EntityId` type: 0 uses. The word `EntityId` appears 25 times in code, docs and samples as the `string EntityId` field of the lifecycle events (`NetworkEntitySpawned`, `NetworkEntityDespawned`).

| Path:line | Code | What the value is used for | Verdict |
|---|---|---|---|
| `Runtime.Physics/ColliderLibrary.cs:56,61,62,63` | `Key.GetHashCode()` mixes `(int)Shape`, `Size.GetHashCode()`, `Filter.GetHashCode()`, `Material.GetHashCode()` | Dedupe key for shared collider blobs in an in-memory `Dictionary<Key, Entry>`. `Equals` compares the same four fields. | safe (consistent with `Equals`, per library, never stored) |
| `Runtime.Physics/PhysicsPairKey.cs:52` | Hash of `A.Index`, `A.Version`, `B.Index`, `B.Version` | Key for a physics contact pair in the current world. `Entity` index and version are valid for one world only. | safe (per-world, per-frame data, not persisted) |
| `Runtime/Configuration/ViewArchetypeLibrary.cs:51` (comment) and `HashName` | Comment: `string.GetHashCode()` is deliberately not used. `HashName` uses FNV-1a, 32 bit. | A name hash that is stored in a blob that outlives the process. | safe (this is the right pattern for a persisted hash) |
| `Tests/Editor.Netcode/AdapterParityTests.cs:388,425` | `ParityAction.GetHashCode()`, `ParityEvent.GetHashCode()` | Hash of test value structs. `Equals` compares a superset of the hashed fields. | safe (test, consistent) |
| `Runtime.Netcode/EntityLifecycleEvents.cs:83,103,142,161` | `public readonly string EntityId` | Server entity id as a string. | safe |
| `Samples~/NetworkedPrediction/NetworkLifecycleLog.cs:49,55`, `Samples~/PhaseBShowcase/Lifecycle/LifecycleEventsAndMinimapShowcase.cs:226,227,236,237`, `Tests/Editor.Netcode/NetworkEntityLifecycleTests.cs:49,105`, `Tests/Editor.Netcode/NetworkLifecycleEventTests.cs:108,112,163,171,419,420,449,462`, `Documentation~/NETWORK-LIFECYCLE.md:33,34,38,136,137`, `README.md:58` | `e.EntityId` string reads in samples, tests and docs | Log text, test asserts, minimap key by server id. | safe |

Object-keyed collections (second grep):

| Path:line | Code | Use | Verdict |
|---|---|---|---|
| `Runtime/Provisioning/PooledViewAssetProvider.cs:93` | `Dictionary<GameObject, Lease> _leases` | Maps a live pooled instance back to its lease so release is O(1). Instance to lease only, never an entity id. | safe (in-memory, per provider; the instance is the key by reference) |
| `Runtime/Views/ViewOverlayReconciler.cs:65,66` | `Dictionary<Entity, TElement>`, `HashSet<Entity>` | Overlay element per ECS entity in one world. | safe (per world; not stored; `Entity` is not a Unity object id) |
| `Samples~/AnimationAndEvents/Scripts/PrimitiveViewAssetProvider.cs:61`, `Samples~/HybridViews/PrimitiveViewAssetProvider.cs:61`, `Samples~/NetworkedPrediction/PrimitiveViewProvider.cs:23`, `Samples~/StressBenchmark/HybridBenchmark.cs:92` | `Dictionary<GameObject, string>` | Sample view providers: instance to asset key, to find the right pool on release. | safe (in-memory, sample) |
| `Tests/Editor/ViewOverlayConsumerTests.cs:196` | `Dictionary<Entity, string>` | Test double. | safe (test) |

UnityDots count: 0 fix, 0 ticket, all hits safe.

## UIToolkit (`9ddcdea`, `v0.14.1` plus 3 commits)

`GetInstanceID` calls: 0. `GetEntityId` in code: 0. One mention of `GetEntityId` exists in `CHANGELOG.md:143` and only explains that VContainer 1.18.0 is the oldest tag that uses it.

| Path:line | Code | What the value is used for | Verdict |
|---|---|---|---|
| `Runtime/Motion/MotionEasing.cs:137` | `((int)m_Kind * 397) ^ m_X1.GetHashCode() ^ (m_Y1.GetHashCode() << 1) ^ ...` | Hash of a cubic-bezier easing struct. `Equals` (line 133) compares the same fields. | safe (consistent, in-memory) |
| `Tools~/SourceGenerator/Cuvara.UIToolkit.SourceGenerator/EquatableArray.cs:46,51` | `hash = hash * 31 + item.GetHashCode()` | Hash for incremental source-generator caching in the compiler. Equality compares items in order. | safe (build-time only, consistent with `Equals`) |
| `Samples~/SocialChat/Tests/FakeSocialChat.cs:56` | `unchecked(((int)Kind * 397) ^ StringComparer.Ordinal.GetHashCode(Target))` | Hash for a fake chat channel key in a sample test double. `Equals` is ordinal on the same fields. | safe (sample, consistent) |
| `Tests/Runtime/Ecs/EcsViewModelBridgeTests.cs:37` | `(Health, MaxHealth, Caption).GetHashCode()` | Hash of a test view model. `Equals` compares the same three fields. | safe (test) |
| `Runtime/Prototype/PrototypeRunner.cs:1092` | Comment about `RuntimeHelpers.PrepareMethod` | Not an identity use. | safe (comment) |
| `Runtime/Collections/UIToolkitGridAdapter.ItemViews.cs:52`, `Runtime/Collections/UIToolkitMultiTemplateListAdapter.ItemViews.cs:77` | `Dictionary<VisualElement, ...>` | Maps a row or shell element to its item views. Object key by reference. | safe (in-memory, per adapter) |
| `Runtime/Motion/MotionHandle.cs:170,203,371,415`, `Editor/FigmaCore/FigmaImportResultReader.cs:204` | `ReferenceEquals(...)` | Same-target and same-owner checks in the motion system and the Figma import reader. No id or hash is taken. | safe (reference checks) |

UIToolkit count: 0 fix, 0 ticket, all hits safe.

## Client (`a0ba405`)

Searched: 519 tracked `.cs` files under `Assets/`. `GetInstanceID` in `.cs`: 0. `GetEntityId` in `.cs`: 0.

`GetHashCode` overrides:

| Path:line | Code | What the value is used for | Verdict |
|---|---|---|---|
| `Assets/Scripts/Gameplay/Inventory/InventoryRow.cs:55` | `(InstanceId ?? "").GetHashCode()` | Hash of a UI row. `InstanceId` is the server inventory item id (string). `Equals` (line 47) compares `InstanceId` and more fields, so equal rows have equal hashes. | safe (not a Unity id; in-memory) |
| `Assets/Scripts/Gameplay/Stats/PlayerStatsSnapshot.cs:102` | `(Level ?? -1) * 397 ^ (Mana ?? -1) ^ Statuses.GetHashCode()` | Hash of a stats snapshot. `Statuses` is a `string`, so this is a string hash. `Equals` (line 96) compares the same four fields. | safe |
| `Assets/Scripts/UI/Hud/Ecs/HudState.cs:65` | `System.HashCode` over `Hp`, `MaxHp`, `PosX`, `PosZ`, `PlayersVisible`, `EntitiesVisible`, `HasLocalPlayer` | Change detection for the HUD state. `Equals` (line 52) compares the same seven fields. | safe |
| `Assets/Scripts/UI/Party/PartyMemberRow.cs:37,41` | `StringComparer.Ordinal.GetHashCode(UserId)` plus two flags | Hash of a party row. `Equals` is ordinal on `UserId` plus the flags. | safe |

String ids that match the broad grep (not Unity object ids):

- `InstanceId`: 50 lines in 16 files (`ResourceService`, `ShopService`, `InventoryRow`, `InventoryService`, `GameplayPanelViewModel`, `InventoryItemView`, `InventoryViewModel`, `ShopViewModel`, and tests). It is the server inventory item instance id, a string sent in the `EquipRequest`, `UseItemRequest` and `SellRequest` messages. Verdict: safe. It is a server-issued id, which is the right kind of key.
- `EntityId` / `entityId`: 16 lines in 7 files (`InventoryService.PickupAsync(string entityId, ...)`, `RejoinStateTracker.observedEntityId`, the DOTS sample `LifecycleEventsAndMinimapShowcase.cs:226,227,236,237`, and tests). All are the server entity id as a string. Verdict: safe.

Object-keyed collections:

| Path:line | Code | Use | Verdict |
|---|---|---|---|
| `Assets/Scripts/DI/Dots/PrimitiveViewAssetProvider.cs:31,76,95,137` | `Dictionary<GameObject, string> keys` | Maps a live view instance to its asset key. The entry is removed on release (line 95). | safe (per-session, by reference, cleaned up) |
| `Assets/Scripts/Benchmark/EntityCap/GameObjectEntityCapArm.cs:118,127` | `HashSet<GameObject> tinted` | G14 harness: tint each instance once. | safe (benchmark harness, per run) |
| `Assets/Scripts/UI/Hud/SafeArea/DocumentSafeArea.cs:12` | `ConditionalWeakTable<VisualElement, DocumentSafeArea>` | Attach a safe-area binding to a UI element. Weak, no id. | safe |
| `Assets/Scripts/UI/Settings/SettingsEntryPoint.cs:31` | `HashSet<VisualElement> themedScreens` | Track screens already themed. | safe |
| `Assets/Tests/Editor/UI/Settings/SettingsViewTests.cs:62` | `HashSet<VisualElement>` | Test. | safe (test) |

Hits outside `Assets/` code (whole-repo `GetInstanceID` grep, 7 lines):

| Path:line | What it is | Verdict |
|---|---|---|
| `.claude/skills/unity-skill-create/SKILL.md:117` | An example snippet in an agent skill: `InstanceID = go.GetInstanceID()`. It teaches agents to write the deprecated call. It is not compiled. | **ticket** (client: replace the snippet with `GetEntityId` or a server id; see follow-ups) |
| `CHANGELOG.md:712,719`, `docs/plans/unity-6000-6/compile-report.md:122,146`, `docs/plans/unity-6000-6/plan.json:5,16` | History of the 6000.6 upgrade. The one real call was in a third-party package (`com.gdk.core`, `SoundManager.cs`) and was fixed upstream of this commit. | safe (history, no live call) |

Client count: 0 fix, 1 ticket, all other hits safe.

## Summary count

| Repo | Commit | Hits reviewed (grouped as above) | safe | fix | ticket |
|---|---|---|---|---|---|
| Netcode | `7f248ad` | 6 identity rows plus 11 object-identity rows | all | 0 | 0 |
| UnityDots | `d8ab6a1` | 6 identity rows plus 4 object-keyed rows | all | 0 | 0 |
| UIToolkit | `9ddcdea` | 7 rows | all | 0 | 0 |
| Client | `a0ba405` | 4 hash overrides, 2 string-id groups, 5 object-keyed rows, 2 outside-`Assets/` rows | all except 1 | 0 | 1 |
| Total | | | | 0 | 1 |

`.meta` null references (`icon: {instanceID: 0}`): 59 + 11 + 218 + 35 lines, all `0`, all safe.

## Follow-ups for the run lead

1. **Client ticket (low).** `.claude/skills/unity-skill-create/SKILL.md:117` in IndieRPGMMOAdventure shows `GetInstanceID()` in an example. On Unity 6000.6 that call does not compile (`CS0619`). Change the example to use `GetEntityId()` (and say it must not be a persistent or network key), or use a server id. This task cannot edit the client.
2. **Optional guard (Netcode, outside this task's paths).** There is no automated check that blocks `GetInstanceID` in `Runtime/`. The compiler now blocks it on 6000.6, but not for a cast of `EntityId` to an int or for `GetHashCode()` on a `UnityEngine.Object` used as an id. A small CI grep step over `Runtime/` (reject `GetInstanceID`, `GetEntityId` and `.GetHashCode()` on a Unity object) would keep the rule. Netcode, a CI change is needed in `.github/workflows/`, outside this task's paths.
3. **No Netcode code fix.** Netcode, no fix needed in `Runtime/`. The identity rule in `Documentation~/GAMEOBJECTS.md:95` and `Documentation~/NETCODE.md:130` still matches the code.
4. **Earlier audit.** `Documentation~/plans/s12-gameobject-first/report.md` (lines 86 to 88) holds the s12 audit of Netcode and the client `Assets/Scripts`. This audit repeats it with exact commands and widens it to UnityDots, UIToolkit and the whole client `Assets/` tree. The results agree.
