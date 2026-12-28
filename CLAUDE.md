# CLAUDE.md

Instructions pour Claude Code (et tout contributeur) travaillant sur ce dépôt.

## Règles

- **Ne jamais supposer le contenu d'un fichier sans l'avoir lu.** Avant de citer un chemin, un nom de
  fichier, une option ou une commande, vérifie qu'il existe réellement dans le dépôt (`ls`, `find`,
  `grep`, lecture du fichier). N'invente aucun chemin.
- **Tenir ce fichier à jour.** Revérifie-le de temps en temps, et à chaque changement du build, du
  packaging ou de la CI : chaque information doit être encore exacte et utile pour développer sur ce
  dépôt. Supprime ce qui est obsolète, regroupe ce qui fait doublon, garde-le concis. Montre les
  changements à l'utilisateur avant de les committer.

## Le fork

**NMA Community Edition** est un fork communautaire non officiel de
[Nexus-Mods/NexusMods.App](https://github.com/Nexus-Mods/NexusMods.App), centré sur **Linux**
(Steam/Proton, GOG via Heroic ou Lutris, Epic via Heroic, préfixes Wine) et distribué en **AppImage**. Une
version Windows (installateur et zip, non signés) est construite à partir du même code.

- AppId `com.nmacommunity.app`, nom affiché `NMA Community Edition`, binaire `NMAcommunity.App`.
- Application : `src/NexusMods.App/NexusMods.App.csproj`. Solution : `NexusMods.App.sln`.
- Les projets ciblent `net10.0` (`Directory.Build.props`). `global.json` prend le SDK 10.0.x le plus récent
  installé, jamais un SDK 11 (`rollForward: latestFeature`), et fait tourner `dotnet test` sur
  Microsoft.Testing.Platform (voir « Tests »). Le SDK 11 retirait 7-Zip des paquets Windows.

## Vortex comme référence

[Nexus-Mods/Vortex](https://github.com/Nexus-Mods/Vortex), l'autre gestionnaire de mods de
Nexus Mods (Electron/TypeScript), sert de référence sur les jeux. Il est sous GPL-3.0, comme
NMA : on peut adapter sa logique en C#, en citant le fichier d'origine dans le commit ou un
commentaire. On y reprend ce qu'il sait des jeux, pas son code tel quel.

```bash
# En lecture seule, hors de ce dépôt. GIT_LFS_SKIP_SMUDGE : le proxy de
# l'environnement cloud ne sert pas Git LFS.
GIT_LFS_SKIP_SMUDGE=1 git clone --depth 1 \
  https://github.com/Nexus-Mods/vortex ../nexus-mods/vortex
```

- `extensions/games/game-<jeu>/` : identifiants de magasin, installateurs,
  ordre de chargement et outils de 86 jeux, dont The Witcher 3, Baldur's Gate 3,
  Fallout 4 et Skyrim. L'extension Cyberpunk 2077 y est minimale.
- `src/renderer/src/extensions/nexus_integration/util/graphQueries.ts` :
  les requêtes GraphQL de Nexus Mods, dont `modRequirements`.
- `src/renderer/src/util/linux/` : la détection de Proton et des dossiers
  de Steam sous Linux.

## Build

Le build échoue sans :

- **le sous-module `extern/SMAPI`** (`Missing SMAPI submodule!`). Le hook `SessionStart` de
  `.claude/settings.json` lance `git submodule update --init --recursive` à chaque session.
- **un accès réseau à `data.nexusmods.com`**, où `src/NexusMods.Networking.NexusWebApi` télécharge
  `games.json` (dans son `obj/`) s'il est absent. Sinon, `curl` échoue avec `error MSB3073`. En
  environnement cloud, ce domaine doit être autorisé.

Redirige toujours la sortie vers un fichier et n'affiche que les erreurs et le résumé, **jamais les
avertissements**, sauf demande explicite :

```bash
dotnet build --configuration Release > /tmp/build.log 2>&1
grep -E "error|Build succeeded|Build FAILED" /tmp/build.log | grep -v ': warning ' | tail -50
```

Le `grep -v ': warning '` est nécessaire, car certains avertissements contiennent le mot « error »
(CS8785, CS0618).

**Disque** : sans les options MSBuild de hard links, le build complet (tests inclus) remplit le disque de
la VM cloud. Elles y sont définies en variables d'environnement, comme dans les workflows. Ailleurs,
passe-les explicitement :

```bash
dotnet build --configuration Release \
  -p:CreateHardLinksForCopyLocalIfPossible=true \
  -p:CreateHardLinksForCopyFilesToOutputDirectoryIfPossible=true \
  -p:CreateHardLinksForAdditionalFilesIfPossible=true \
  -p:CreateHardLinksForCopyAdditionalFilesIfPossible=true > /tmp/build.log 2>&1
```

En cas de « no space left on device », supprime les dossiers `bin/` et `obj/` puis relance le build.

## Tests

Même règle que pour le build : sortie dans un fichier, n'afficher que les résumés et les tests en échec.

```bash
dotnet test --configuration Release --treenode-filter "/**[(RequiresNetworking!=True)&(FlakeyTest!=True)]" \
  --ignore-exit-code 8 > /tmp/test.log 2>&1
grep -E "^failed |\) failed|^Handshake failures|^\s+(total|failed|succeeded|skipped|error):" /tmp/test.log
```

- Les tests tournent sur Microsoft.Testing.Platform : chaque projet `*.Tests` est un exécutable. Les projets
  xunit 2 passent par `YTest.MTP.XUnit2`, ajouté par `tests/Directory.Build.props`. `NexusMods.Backend.Tests`
  et `NexusMods.Sdk.Tests` utilisent TUnit, qui a son propre runner, et retirent ce paquet.
- `--treenode-filter` marche avec xunit et TUnit (`--filter` seulement avec xunit). Il exclut les tests
  marqués `[Trait("RequiresNetworking", "True")]` (réseau, parfois une clé `NEXUS_API_KEY`) ou
  `[Trait("FlakeyTest", "True")]` (en TUnit : `[Property(...)]`). Marque ainsi tout nouveau test qui fait
  un appel HTTP réel. `--ignore-exit-code 8` évite l'échec d'un projet dont le filtre exclut tous les tests.
- Un test d'une fonction propre à Linux (préfixes Wine, Heroic, Lutris, Proton, protontricks) se marque
  `[RunOn(TUnit.Core.Enums.OS.Linux)]` en TUnit, ou `[LinuxOnlyFact]` (dans `NexusMods.Games.TestFramework`)
  en xunit. Sous Windows, il est compté comme ignoré.
- `tests/Directory.Build.targets` lance les tests depuis leur dossier de sortie, comme VSTest : des tests
  lisent leurs ressources par un chemin relatif.
- Une bibliothèque d'aide sous `tests/` qui référence xunit doit déclarer `<IsTestProject>false</IsTestProject>`,
  sinon `dotnet test` la prend pour un projet VSTest et refuse de démarrer.
- Snapshots (Verify) : en cas d'écart, un `*.received.*` (ignoré par git) apparaît à côté du
  `*.verified.*`. Si le changement est voulu, renomme le `.received` en `.verified`.

## Packaging

La configuration PupNet est dans `src/NexusMods.App/app.pupnet.conf`. Il faut :

- **PupNet 1.10.0**, un outil `net10.0`.
- **`appimagetool-x86_64.AppImage` dans le `PATH`**, car PupNet ne l'embarque plus depuis la 1.9.0.

```bash
dotnet tool install --global KuiperZone.PupNet --version 1.10.0
mkdir -p ~/.local/bin   # ~/.local/bin doit être dans le PATH
curl -fsSL -o ~/.local/bin/appimagetool-x86_64.AppImage \
  https://github.com/AppImage/appimagetool/releases/download/1.9.1/appimagetool-x86_64.AppImage
chmod +x ~/.local/bin/appimagetool-x86_64.AppImage

cd src/NexusMods.App
APPIMAGE_EXTRACT_AND_RUN=1 pupnet -y -k AppImage -p DefineConstants=INSTALLATION_METHOD_APPIMAGE
# -> src/NexusMods.App/Deploy/OUT/NMAcommunity.App.x86_64.AppImage (Deploy/ est ignoré par git)
```

- `APPIMAGE_EXTRACT_AND_RUN=1` lance `appimagetool` sans FUSE (CI, conteneurs).
- La version vient de `AppVersionRelease` dans `app.pupnet.conf`, ou de `-v <version>`. Elle devient aussi
  la version de l'app, que le vérificateur de mises à jour compare aux tags des releases.
- `DefineConstants` fixe la méthode d'installation (`INSTALLATION_METHOD_APPIMAGE`, `_INNO_SETUP` ou `_ARCHIVE`).
  Le vérificateur de mises à jour propose le fichier de la release qui lui correspond : `.AppImage`, `.exe`, ou
  un zip dont le nom contient `.win-`.

### Windows

`build-windows.yml` construit sous Windows l'installateur Inno Setup (`-k Setup`), qui demande le compilateur
`iscc` d'Inno Setup et donc Windows, et le zip (`-k zip`). Sous Linux, seul le zip se construit :

```bash
cd src/NexusMods.App
pupnet -y -k zip -r win-x64 -p DefineConstants=INSTALLATION_METHOD_ARCHIVE
# -> src/NexusMods.App/Deploy/OUT/NMAcommunity.App-<version>.win-x64.zip
```

Rien n'est signé : SmartScreen avertit au premier lancement de l'installateur.

## CI (GitHub Actions)

- `build-appimage.yml` : à chaque push (toutes branches), pour les PR venant d'un fork, à la demande, et appelé
  par `release.yaml`. Publie l'artifact `nma-appimage`.
- `build-windows.yml` : mêmes déclencheurs, sous Windows. Publie l'installateur (`nma-windows-setup`) et le zip
  (`nma-windows-zip`). Lance l'app du zip et échoue si elle ne tourne plus au bout d'une minute ; le journal de
  l'étape montre alors les logs de l'app.
- `tests.yml` : à chaque push qui touche au code et pour les PR venant d'un fork, avec la commande ci-dessus (plus
  `--timeout 20m`), sous Linux (`test`) et sous Windows (`test-windows`).
- Les trois sautent les PR d'une branche du dépôt, déjà couvertes par le push de la branche. Sur une PR venant
  d'un fork, ils construisent ou testent la PR fusionnée dans `main`, avec un jeton en lecture seule et sans
  secrets.
- `tests.yml` utilise le SDK .NET 10 des images `ubuntu-latest` et `windows-latest`. `build-appimage.yml` et
  `build-windows.yml` installent d'abord le dernier SDK 10 avec `actions/setup-dotnet` : l'app embarque le
  runtime que connaît ce SDK, et celui de l'image a souvent quelques correctifs de retard. Si le CDN de
  Microsoft échoue (erreurs 409 déjà vues), ils gardent celui de l'image. Sans aucun SDK 10, une étape de
  vérification échoue avec un message explicite.
- `labels.yml` : crée ou met à jour les labels de `.github/labels.json` quand ce fichier change sur `main`, ou
  à la demande. Un label utilisé par un modèle d'issue, dependabot ou un workflow doit y figurer : sinon les
  modèles d'issues et dependabot l'ignorent.
- `stale.yaml` : chaque jour, marque « Stale » les issues et les PR étiquetées `needs-response` sans activité
  depuis 7 jours, et ferme ces issues 14 jours plus tard. Il ne ferme jamais de PR.
- `vulnerable-packages.yml` : chaque lundi et à la demande, échoue si un paquet NuGet, direct ou indirect, a une
  vulnérabilité connue (`dotnet list package --vulnerable --include-transitive`). Dependabot ne voit pas les
  dépendances indirectes.
- Chaque workflow déclare ses propres droits (`permissions:`) : les « Workflow permissions » du dépôt peuvent
  rester en lecture seule. Un nouveau workflow doit déclarer les siens.
- Dependabot : seulement les actions GitHub, chaque semaine. Les paquets NuGet se mettent à jour à la main avant
  une release, en une seule PR, sans version majeure. À traiter à part : Avalonia (tester l'interface), MnemonicDB
  (la base de données des joueurs), `Microsoft.CodeAnalysis.CSharp*` (liée à la version du compilateur) et
  `System.CommandLine` (sa version finale casse `NexusMods.SingleProcess`).

## Release

Numérotation `MAJEUR.MINEUR.CORRECTIF` : un correctif (1.2.1) pour des corrections de bugs ou une mise à
jour de .NET ou des dépendances ; une mineure (1.3.0) pour une nouveauté visible (jeu, lanceur, fonction) ;
une majeure (2.0.0) pour un changement qui casse l'existant (données plus lisibles, plateforme abandonnée).

1. Une PR :
   - ajoute `.github/release-notes/vX.Y.Z.md`, que Claude rédige à partir des commits depuis le dernier
     tag, au format de `v1.2.0.md` : « Highlights » (changements visibles), « Full changelog » (un commit
     par ligne), « Install » ;
   - met `AppVersionRelease` à `X.Y.Z[1]` dans `src/NexusMods.App/app.pupnet.conf`.
2. Une fois la PR mergée, lance **Actions → Release** avec `vX.Y.Z`. Le `v` doit être minuscule : les
   versions 1.1.0 et antérieures de l'app ne reconnaissent pas un `V` majuscule. Le workflow refuse un tag
   existant ou des notes absentes, compile l'AppImage, l'installateur et le zip Windows du commit visé avec
   cette version et crée la release avec ces trois fichiers (en brouillon par défaut).
3. Teste l'AppImage, et si possible l'installateur Windows, du brouillon, puis publie la release.
