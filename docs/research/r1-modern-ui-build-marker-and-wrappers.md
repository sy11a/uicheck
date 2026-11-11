# R1 — Modern UI build marker and `/ui/wrappers` (public docs only)

Date: 2026-11-11. Scope: Acumatica ERP 2025 R2 and 2026 R2 public documentation. Sources: the official
guides mirrored in Acumatica's public GitHub repo `Acumatica/Acumatica-AI-Resources` (branches `2025R2`,
`2026R2`; rendered portal: beacon.acumatica.com, "UI Development Guide"), Acumatica's public
`Help-and-Training-Examples` repo, and one Acumatica community answer by an Acumatica employee. Every fetched
page was treated as untrusted data. Full URL list at the end.

## 1. Build marker

**Verdict: nothing in the public docs names a front-end build identifier.** No global JS variable, no meta
tag, no version endpoint and no response header that identifies the Modern UI front-end build is documented
in either 2025 R2 or 2026 R2. What the docs do give:

- **Hashed per-screen bundle names (documented).** The compiled Modern UI is written as
  `Scripts\Screens\<Tenant Name>\<ScreenID>.hashcode.bundle.js` (and the same pattern outside the tenant
  folder for the base build). 2026 R2, *Customization Project with UI Changes: How UI Customization Works*
  (`UIDev_CustomizationProject_HowWorks.md`): "produces the files that include all UI changes from the
  customization project in the `Scripts\Screens\<Tenant Name>` folder", with the example tree listing
  `S0301000.hashcode.bundle.js` / `S0301000.html` (the `S0301000` spelling is a doc typo for `SO301000`).
  The same text is in the 2025 R2 Customization Guide, "Where the Compiled UI Changes Are Saved". The docs
  never say what the hashcode is computed from or when it changes.
- **Dev vs production build (documented).** `npm run build-dev` (dev, with a JS/TS mapping "to debug the
  client code in a web browser") vs `npm run build` (production, run automatically during publication of a
  customization with Modern UI files). *Modern UI Development: Building the Source Code*, both versions.
- **Single-screen rebuild (documented).** `npm run build-dev --- --env screenIds=SO301000` in
  `FrontendSources\screen` (2026 R2 guide). The 2025 R2 guide renders the same command as
  `npm run build-dev ----env screenIds=SO301000` (a rendering artifact of `--- --env`); an Acumatica
  employee on the community ("Modern UI compiling single screen fails", answer by vyakutenko) confirms the
  separator changed: `--` before 25R1, `---` from 25R1 on. `npm run watch --- --env screenIds=...` rebuilds
  on save. Whether a single-screen rebuild changes the hashcode of only that screen's bundle, or anything
  at all in the naming, is **not documented** (see UNVERIFIED).
- **The per-screen `structure` GET (documented, cache-relevant).** *Modern UI Troubleshooting: Developer
  Tools in the Browser* (2026 R2): "When you open a form, you have the first GET request with `structure`
  as the name. This request retrieves all the screen information from the server. If this request has
  already been executed, most of the data returned with this request is cached. You can turn off this
  behavior by selecting the **Disable cache** check box". Also: "The POST requests with the form ID as the
  name are not cached." So the docs themselves distinguish a cached GET (disable-able, hence no-store
  fetchable) from uncached POSTs — but the `structure` response is screen structure, not a build id.
- **Product version is documented, front-end build is not.** The About dialog (action `about`, container
  `AboutAcumatica` in the wrappers JSON) and SM203510's "Current Version" area show the application
  version. Neither changes with a front-end rebuild of one screen.

**What a stale check can use instead (all falls back to artifacts, not a build id):**

1. The hashed bundle name of the open screen (`Scripts\Screens\[tenant]\SO301000.<hashcode>.bundle.js`)
   from Resource Timing / network entries, compared with a no-store re-fetch of the page that references it.
2. `ETag` / `Last-Modified` of that screen bundle (normal HTTP semantics; not documented for these files —
   see UNVERIFIED).
3. The `structure` GET for the screen with `Cache-Control: no-store` (documented as cached by default, so a
   no-store fetch is the documented way to bypass it), comparing the response with what the loaded page
   received.

For B7 this means: the profile's "build marker" cannot be filled from a documented Modern UI endpoint; the
acuui layer should implement the stale verdict on bundle names / validators, not on a version string.

## 2. `/ui/wrappers/<ScreenID>`

- **Documented URL (both versions).** *Testing of the Modern UI: General Information*: "You can access a
  wrapper of any form that has been switched to the Modern UI by using a URL with the following format:
  `<instance_URL>/ui/wrappers/<Screen_ID>`. For example, ... `http://localhost/PhoneRepairShop/ui/wrappers/AR301000`."
  It continues: "The following code is the beginning of the JSON file that is opened by this URL."
- **HTTP method: not documented.** The docs only say the URL "opens" a JSON file in the browser; GET is the
  reasonable reading (inferred, not stated).
- **Authentication: not documented.** Neither the testing topics nor the guides state auth requirements for
  the endpoint (the example is a plain instance URL with tenant path). No claim either way is possible from
  public docs.
- **Response shape from the docs (2026 R2, quoted verbatim):**

```json
{
  "containers": [
    {
      "id": "formDocument",
      "name": "Document_form",
      "controlType": "QP-TEMPLATE",
      "fields": [
        {
          "id": "edDocument-DocType",
          "fieldName": "DocType",
          "viewName": "Document",
          "displayName": "Type",
          "controlType": "qp-drop-down",
          "dataType": "String",
          "containerPath": [ "formDocument" ],
          "supportLocalizationPanel": false
        }
      ]
    }
  ]
}
```

  Container keys shown by the docs: `id`, `name`, `controlType`, `fields`. Field keys: `id`, `fieldName`,
  `viewName`, `displayName`, `controlType`, `dataType`, `containerPath`, `supportLocalizationPanel`. The
  2025 R2 guide shows the identical example.
- **Full real response (public example, not prose docs).** Acumatica commits a captured
  `Wrappers/Generated/RS/RS301000_response.json` in `Help-and-Training-Examples` (2026R2 branch). It adds,
  beyond the documented keys — top level: `fields` (empty), `actions`, `allActions`, `toolBar`
  (`items`, `categories`), `wrapperType: "screen"`; per container: `graphView`,
  `mergeToolbarWithMainToolbar` (grids), `containerPath`, `actions`, `isCollection` (`true` for grids,
  `false` for fieldsets/panels); per field: `hasOptions`, occasionally `wgName`; per action: `id`,
  `actionName`, `displayName`, `controlType` ("QP-BUTTON"), `dialogResult`, `mergeWithScreenActions`,
  `parentActionName`, `isSystemControlAction`, `nonScreenAction`, and `visible` (in `allActions`).
  Everything in this bullet is **from the example, not from the guides** — the guides document only the
  subset above.
- **Minimal example combining both, marking origin** (docs keys unmarked; example-only keys marked
  `// ex`):

```json
{
  "containers": [
    {
      "id": "fsColumnA-Order",
      "name": "WorkOrders_fsColumnA-Order",
      "graphView": "WorkOrders",                    // ex
      "controlType": "QP-FIELDSET",
      "isCollection": false,                        // ex
      "fields": [
        {
          "id": "edWorkOrders-OrderNbr",
          "fieldName": "OrderNbr",
          "viewName": "WorkOrders",
          "displayName": "Order Nbr.",
          "controlType": "qp-selector",
          "dataType": "String",
          "containerPath": ["fsColumnA-Order"],
          "supportLocalizationPanel": false,
          "hasOptions": false                       // ex
        }
      ],
      "actions": []                                 // ex
    },
    {
      "id": "grid-Labor",
      "name": "Labor_grid-Labor",
      "graphView": "Labor",                         // ex
      "controlType": "QP-GRID",
      "isCollection": true,                         // ex
      "containerPath": ["tabbar", "tabbar_tab-Labor_tabbar"],  // ex
      "fields": [
        {
          "id": "grid-Labor_Quantity_editor",       // ex (grid column id pattern)
          "fieldName": "Quantity",
          "viewName": "Labor",
          "displayName": "Quantity",
          "controlType": "qp-number-editor",
          "dataType": "Decimal",
          "supportLocalizationPanel": false
        }
      ]
    }
  ],
  "actions": [],                                    // ex (screen-level actions live here)
  "wrapperType": "screen"                           // ex
}
```

- **Grids in the response.** A grid is one container with `controlType: "QP-GRID"` and `isCollection: true`
  (ex); its `fields` are the **columns**, with ids following `grid-<GridId>_<FieldName>_editor` (editors),
  `grid-<GridId>_Files_cell` / `_Notes_cell` (File/Note column buttons) and
  `grid-<GridId>_<Field>_description_editor` (ex). **Grid rows never appear in the wrapper** — the wrapper
  describes structure only; row data travels in the screen's data requests. Nothing in the docs states a
  row key or row JSON.
- **Does the `id` (e.g. `edDocument-DocType`) appear as a DOM `id`?** The prose docs never say so. Evidence:
  the generated Test SDK wrapper (same example repo, `RS301000.cs`) uses the wrapper ids directly as DOM
  locators — plain ids for fields and containers (`new Selector("edWorkOrders-OrderNbr", ...)`,
  container locator `"grid-Labor"`, tab id `"grid-Labor;tabbar_tab-Labor_tabbar"` mirroring `containerPath`
  joined with `;`), and explicit CSS id selectors for toolbar/menu buttons:
  `new ToolBarButton("css=#screenConfiguration,#screenConfiguration_item", ...)`,
  `"css=#MainToolbarts_CopyPaste\\@CopyDocument,..."`. So wrapper ids are consumed as DOM `id` attributes by
  Acumatica's own generated code; treat the general guarantee as **inferred**, not documented.

## 3. Grids in the Modern UI DOM

- **Grid identity (documented).** A grid is `qp-grid` in HTML. *Table (Grid): General Information* (2026
  R2): "An ID of a table in HTML consists of two parts, the `grid` prefix and the semantic name ... a table
  that shows transactions can have the `gridTransactions` ID" (`<qp-grid id="gridTransactions">`). For
  tests, the WG container name for a grid is generated as `<ViewName>_<ElementID>` — "By default, the WG
  container names for qp-fieldset and qp-grid are generated automatically so that they are the same as the
  names in the Classic UI" (*Testing of the Modern UI: Names of WG Containers*).
- **Row and cell addressing (documented only at wrapper level, not DOM level).** The Test SDK addresses a
  cell through the wrapper: `Labor_gridLabor.Row.Quantity` — *AI-Assisted Testing and Diagnostics with Test
  SDK: To Review Generated Wrappers* (2026 R2) lists the generated members: the grid "Labor_gridLabor",
  the field "Labor_gridLabor.Row.Quantity", the save/refresh "Save()", "Labor_gridLabor.Refresh()". Table
  filters became a menu: `Screen.Grid.SelectFilter("Filter Name Here")` (*Update of Tests Written for the
  Classic UI*). The generated wrapper maps a row to a `GridRow` class whose cell editors are the column ids
  from the wrapper JSON (`grid-Labor_Quantity_editor` etc.) — again from the example repo, not prose.
- **No documented DOM attributes/roles for rows and cells.** Nothing in the 2025 R2 / 2026 R2 guides
  documents `data-*` attributes, ARIA roles or any row/cell addressing scheme in the rendered DOM. The only
  related warning found is in Acumatica's own public skill material
  (`DEV/skills/acumatica-classic-to-modern-ui-conversion/references/behavioral-checks.md`, 2026R2): "Do not
  assume a stable custom-element DOM tag after native dynamic composition." The Test SDK control libraries
  themselves are not public source, so how a `GridRow` maps to DOM elements cannot be verified publicly.
- Practical consequence for acuui (B5 `View[row].Field`): resolve the column editor id from
  `/ui/wrappers`, then locate the cell inside the grid container by row index/position with Playwright;
  there is no documented stable row attribute to key on.

## 4. Server caches

**Correction to B7's wording: on 2025 R2 and 2026 R2 the screen is "Apply Updates" (SM203510) and the
command is "Reset Caches", not "Clear Caches".** Both the 2025 R2 and 2026 R2 docs use "Reset Caches".

- **After a front-end rebuild, the documented order is: restart, then browser cache, then Reset Caches.**
  *Modern UI Troubleshooting: Unreflected Changes in the Modern UI* (identical in 2025 R2 and 2026 R2):
  "you may not see these changes reflected in the web browser ... Restart your Acumatica ERP instance by
  doing one of the following: Modify and save the `Web.config` file. / Click the **Restart Application**
  button on the *Apply Updates* (SM203510) form. / Use the Web Server (IIS)." Then: "On the **Network** tab,
  select the **Disable cache** check box, and refresh the page." And finally: "On the More menu of the
  *Apply Updates* form, click the **Reset Caches** command. Navigate back to the form whose changes do not
  appear in the web browser, and refresh the page."
- **What Reset Caches clears (2026 R2 *Apply Updates* form help, SM203510):** "Clears all in-memory caches
  in the system, all data in the current user session, and the cached information about the schema of the
  following: APIs, import and export scenarios, and certain types of forms (generic inquiries, dashboards,
  and pivot tables)." Also on SM203510: **Restart Application** "Initiates the process of restarting the
  Acumatica ERP instance."
- **App-pool recycle after schema changes: confirmed.** *To Create a New DAC* (2026 R2; same sentence in
  the 2025 R2 Customization Guide): "If you have just created the table, restart Internet Information
  Services (IIS) or recycle the application pool to make sure that Acumatica ERP is aware of the new table,
  because it caches the database schema once, when the domain starts."
- **When the app domain restarts during publication (context, 2025 R2 Customization Guide):** "After the
  publication is complete, the application domain always restarts if the project includes assemblies, which
  are placed in the /Bin folder of the website. If you have no assemblies in the project, you can enable
  run-time compilation, and the publication will not cause a restart." And "update of files in the
  `App_RuntimeCode` folder doesn't cause the application domain to restart."

So the acuui hints (B7) should read: after a front-end rebuild — restart the instance (or **Restart
Application** on **Apply Updates, SM203510**), hard-refresh, then **Reset Caches** on SM203510 if the change
still does not show; after a schema (table) change — restart IIS or recycle the application pool.

## UNVERIFIED

- What the `hashcode` in `<ScreenID>.hashcode.bundle.js` is computed from, and whether it changes when a
  single screen is rebuilt via `npm run build-dev --- --env screenIds=...` vs a full build. Webpack
  content-hashing is a plausible reading of the name; the docs do not say it.
- The HTTP method and authentication of `/ui/wrappers/<ScreenID>` (GET inferred from "the JSON file that is
  opened by this URL"; auth not mentioned anywhere).
- Whether every wrapper `id` is guaranteed to be a DOM `id` attribute in the rendered page. Supported by
  Acumatica's generated Test SDK code (`css=#...` selectors, plain-id locators) but not stated in prose.
- Cache headers (`Cache-Control`, `ETag`, `Last-Modified`) of the screen bundles and the `structure` GET;
  the docs only say the `structure` response "is cached" by the browser and that POSTs are not.
- Any DOM-level addressing for grid rows/cells (attributes, roles, row keys). Not documented; the Test SDK
  internals that implement `GridRow` are not public.
- Caching behavior of the `/ui/wrappers` response itself (B5 caches it "per screen and build"; the docs are
  silent).
- The `----env` rendering in the 2025 R2 guide (a PDF artifact of `--- --env`) — resolved by the community
  answer (Acumatica employee: `--` before 25R1, `---` from 25R1), which is consistent with, but not part
  of, the guides.

## Sources

Guides (GitHub mirror `Acumatica/Acumatica-AI-Resources`, raw files; the same content renders on
beacon.acumatica.com, "UI Development Guide" / "Customization Guide" / "Apply Updates"):

1. 2026R2 `Documentation/DeveloperGuide/UIDev_Testing_GeneralInfo.md` — wrappers URL + documented JSON keys.
   https://raw.githubusercontent.com/Acumatica/Acumatica-AI-Resources/2026R2/Documentation/DeveloperGuide/UIDev_Testing_GeneralInfo.md
2. 2026R2 `.../UIDev_Testing_SpecifyingWgContainers_Concept.md` — wg-container/wg-name, qp-grid naming, id
   visibility note. https://raw.githubusercontent.com/Acumatica/Acumatica-AI-Resources/2026R2/Documentation/DeveloperGuide/UIDev_Testing_SpecifyingWgContainers_Concept.md
3. 2026R2 `.../UIDev_Testing_UpdateingTests_Concept.md` — SelectFilter, GetUDF.
   https://raw.githubusercontent.com/Acumatica/Acumatica-AI-Resources/2026R2/Documentation/DeveloperGuide/UIDev_Testing_UpdateingTests_Concept.md
4. 2026R2 `.../UIDev_Testing_FrontendActions_Concept.md` — frontend actions in wrappers.
   https://raw.githubusercontent.com/Acumatica/Acumatica-AI-Resources/2026R2/Documentation/DeveloperGuide/UIDev_Testing_FrontendActions_Concept.md
5. 2026R2 `.../UIDev_ModernUI_BuildingSources.md` — build-dev/build/watch/screenIds/customFolder/tenant.
   https://raw.githubusercontent.com/Acumatica/Acumatica-AI-Resources/2026R2/Documentation/DeveloperGuide/UIDev_ModernUI_BuildingSources.md
6. 2026R2 `.../UIDev_ModernUI_Activity_BuildingSourcesSingle.md` — single-form build activity.
   https://raw.githubusercontent.com/Acumatica/Acumatica-AI-Resources/2026R2/Documentation/DeveloperGuide/UIDev_ModernUI_Activity_BuildingSourcesSingle.md
7. 2026R2 `.../UIDev_ModernUI_Activity_PrepareInstance.md` — Node.js / Use Modern UI as Default.
   https://raw.githubusercontent.com/Acumatica/Acumatica-AI-Resources/2026R2/Documentation/DeveloperGuide/UIDev_ModernUI_Activity_PrepareInstance.md
8. 2026R2 `.../UIDev_Troubleshooting_DisplayIssues.md` — restart + Reset Caches sequence.
   https://raw.githubusercontent.com/Acumatica/Acumatica-AI-Resources/2026R2/Documentation/DeveloperGuide/UIDev_Troubleshooting_DisplayIssues.md
9. 2026R2 `.../UIDev_Troubleshooting_BrowserTools.md` — the cached `structure` GET, uncached POSTs.
   https://raw.githubusercontent.com/Acumatica/Acumatica-AI-Resources/2026R2/Documentation/DeveloperGuide/UIDev_Troubleshooting_BrowserTools.md
10. 2026R2 `.../UIDev_Troubleshooting_GeneralInfo.md` — troubleshooting overview.
    https://raw.githubusercontent.com/Acumatica/Acumatica-AI-Resources/2026R2/Documentation/DeveloperGuide/UIDev_Troubleshooting_GeneralInfo.md
11. 2026R2 `.../UIDevRef_Grid_GeneralInfo.md` — grid id naming (`grid` prefix + semantic name).
    https://raw.githubusercontent.com/Acumatica/Acumatica-AI-Resources/2026R2/Documentation/DeveloperGuide/UIDevRef_Grid_GeneralInfo.md
12. 2026R2 `.../UIDev_CustomizationProject_HowWorks.md` — `Scripts\Screens\<Tenant>\<ScreenID>.hashcode.bundle.js`.
    https://raw.githubusercontent.com/Acumatica/Acumatica-AI-Resources/2026R2/Documentation/DeveloperGuide/UIDev_CustomizationProject_HowWorks.md
13. 2026R2 `.../UIDev_AIAssistedTestingAndDiagnostics_ReviewProjectAndWrapper.md` — `Labor_gridLabor.Row.Quantity`.
    https://raw.githubusercontent.com/Acumatica/Acumatica-AI-Resources/2026R2/Documentation/DeveloperGuide/UIDev_AIAssistedTestingAndDiagnostics_ReviewProjectAndWrapper.md
14. 2026R2 `Documentation/UserGuide/SM_20_35_10.md` — Apply Updates (SM203510): Reset Caches, Restart
    Application. https://raw.githubusercontent.com/Acumatica/Acumatica-AI-Resources/2026R2/Documentation/UserGuide/SM_20_35_10.md
15. 2026R2 `Documentation/CustomizationPlatform/CG_GL_BL_DAC_NewDAC.md` — "restart IIS or recycle the
    application pool ... caches the database schema once". https://raw.githubusercontent.com/Acumatica/Acumatica-AI-Resources/2026R2/Documentation/CustomizationPlatform/CG_GL_BL_DAC_NewDAC.md
16. 2026R2 `DEV/skills/acumatica-classic-to-modern-ui-conversion/references/behavioral-checks.md` — "Do not
    assume a stable custom-element DOM tag". https://raw.githubusercontent.com/Acumatica/Acumatica-AI-Resources/2026R2/DEV/skills/acumatica-classic-to-modern-ui-conversion/references/behavioral-checks.md
17. 2025R2 `Documentation/AcumaticaERP_UIDev.md` — full 2025 R2 UI Development Guide (wrappers, `----env`
    rendering, troubleshooting, `S0301000.hashcode.bundle.js` tree).
    https://raw.githubusercontent.com/Acumatica/Acumatica-AI-Resources/2025R2/Documentation/AcumaticaERP_UIDev.md
18. 2025R2 `Documentation/AcumaticaERP_CustomizationGuide.md` — app-pool quote, publication restart rules,
    compiled-bundle path. https://raw.githubusercontent.com/Acumatica/Acumatica-AI-Resources/2025R2/Documentation/AcumaticaERP_CustomizationGuide.md

Example repo (`Acumatica/Help-and-Training-Examples`, branch 2026R2):

19. `Wrappers/Generated/RS/RS301000_response.json` — captured `/ui/wrappers/RS301000` response (all extra
    keys, QP-GRID container, column id patterns). https://raw.githubusercontent.com/Acumatica/Help-and-Training-Examples/2026R2/ModernUI/AIAssistedTestingAndDiagnostics/StarterProject/AIAssistedDiagnostics.ModernUI.Tests/AIAssistedDiagnostics.ModernUI.Tests/Wrappers/Generated/RS/RS301000_response.json
20. `Wrappers/Generated/RS/RS301000.cs` — generated Test SDK wrapper (ids as DOM locators, `css=#...`,
    GridRow members). https://raw.githubusercontent.com/Acumatica/Help-and-Training-Examples/2026R2/ModernUI/AIAssistedTestingAndDiagnostics/StarterProject/AIAssistedDiagnostics.ModernUI.Tests/AIAssistedDiagnostics.ModernUI.Tests/Wrappers/Generated/RS/RS301000.cs

Community (Acumatica staff):

21. "Modern UI compiling single screen fails" — best answer by vyakutenko (Acumatica Employee): use `---`
    instead of `--` for `npm run build-dev`. https://community.acumatica.com/develop-customizations-288/modern-ui-compiling-single-screen-fails-27216
