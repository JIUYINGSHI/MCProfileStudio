# Third-party notices

## PCL Living Fork workbench

方序 (MC Profile Studio) v2.0 uses MPL-2.0 source from [PCL Living Fork v1.8.1](https://github.com/DDZmumo/PCL-Living-Fork/tree/a65ec28bdb511ab6c89fdfdd37f3d90eedce6996).
Copyright © 2026 PCL Living Fork contributors. The release has an
[MPL file list](https://github.com/DDZmumo/PCL-Living-Fork/blob/a65ec28bdb511ab6c89fdfdd37f3d90eedce6996/licenses/MPL-COVERED-FILES.txt).
The copied support files also retain their upstream SPDX headers.

The MPL-covered files, including the modifications incorporated into the v2.0 executable,
are available under the MPL 2.0 in the [v2.0 corresponding source directory](https://github.com/JIUYINGSHI/MCProfileStudio/tree/v2.0/ThirdParty/PclLiving).
The full [MPL 2.0 text](ThirdParty/PclLiving/LICENSE-MPL-2.0.txt) is included in the source tree.

- `WorkbenchResources.xaml` and `PresentationResources.xaml` extract the used templates from
  `modern/Main/Glass/GlassLauncherView.xaml` and `modern/Main/Glass/GlassPresentationResources.xaml`.
  Attached motion properties are retained. Namespace references, drop-down styling and optional
  row actions are adapted to the host assembly.
- `Glass` and `Motion` hold the covered WPF core source. `GlassComboDropDown.cs` and
  `GlassExpandMotion.cs` come from `modern/Main/Glass`. Host adaptations include logging, bitmap decoding
  through WPF, and nullable annotations.
- MC Profile Studio supplies its own app identity, page content, settings and integration with the upstream components.

## PCL2 WikiEntries

`Assets/WikiEntries.txt` is taken from the public source repository of
[Plain Craft Launcher 2](https://github.com/Hex-Dragon/PCL2). It contains an
offline mapping between CurseForge/Modrinth slugs and Chinese names sourced
from MC Encyclopedia (MC 百科).

MC Profile Studio uses only this data file and independently implements local
JAR matching. It is not affiliated with or endorsed by PCL2 or MC 百科.

- PCL2 repository: https://github.com/Hex-Dragon/PCL2
- PCL2 licence: https://github.com/Hex-Dragon/PCL2/blob/main/LICENCE
- MC 百科: https://www.mcmod.cn/

## Mod distribution APIs

The optional Mod favorite/search/download feature communicates directly with
the public Modrinth API and, when the user supplies their own API key, the
official CurseForge for Studios API. MC Profile Studio is not affiliated with
or endorsed by Modrinth or CurseForge.

- Modrinth API: https://docs.modrinth.com/api/
- CurseForge for Studios API: https://docs.curseforge.com/rest-api/
