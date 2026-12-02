<p align="right"><a href="README.md">English</a> · <b>Français</b></p>

<div align="center">

<img src="assets/polyglotte.png" alt="Logo de Polyglotte" width="112" height="112">

# Polyglotte

**Traduction vocale en temps réel pour Discord, sous Windows et macOS.**<br>
Parle ta langue : ton équipe t'entend dans la sienne, avec ta propre voix.<br>
Ce que disent les autres te revient en sous-titres, ou doublé dans ton casque.

[![CI](https://github.com/Sorok-Dva/polyglotte/actions/workflows/ci.yml/badge.svg)](https://github.com/Sorok-Dva/polyglotte/actions/workflows/ci.yml)
[![Version](https://img.shields.io/github/v/release/Sorok-Dva/polyglotte?sort=semver&label=version)](https://github.com/Sorok-Dva/polyglotte/releases/latest)
[![Licence : MIT](https://img.shields.io/github/license/Sorok-Dva/polyglotte?label=licence)](LICENSE)
[![Systèmes](https://img.shields.io/badge/syst%C3%A8mes-Windows%20%7C%20macOS-4c6ef5)](#installation)
[![Sponsors](https://img.shields.io/github/sponsors/Sorok-Dva?logo=githubsponsors&label=sponsors)](https://github.com/sponsors/Sorok-Dva)

[Site web](https://sorok-dva.github.io/polyglotte/?lang=fr) ·
[Vidéo de démo](https://www.youtube.com/watch?v=iwgb7Es6ySU) ·
[Télécharger](https://github.com/Sorok-Dva/polyglotte/releases/latest) ·
[Installation](#installation) ·
[Fonctionnement](#fonctionnement) ·
[Coût](#coût) ·
[Limites](#limites-connues) ·
[Problèmes connus](#problèmes-connus) ·
[Soutenir le projet](#soutenir-le-projet)

<br>

<img src="docs/images/main-fr.png" alt="Fenêtre principale de Polyglotte : mode Traduire, ma voix traduite en anglais, Discord détecté" width="400">
&nbsp;&nbsp;
<img src="docs/images/translation.png" alt="Fenêtre de traduction : polonais, allemand et anglais des coéquipiers traduits en français, avec le texte d'origine et la langue détectée" width="418">

<br><br>

<a href="https://www.youtube.com/watch?v=iwgb7Es6ySU"><img src="docs/images/demo-video.jpg" alt="Voir la vidéo de démo de Polyglotte sur YouTube" width="560"></a>

</div>

## Pourquoi

Tu joues dans une guilde internationale. La langue commune est l'anglais, l'allemand ou le polonais… Tu la comprends
à peu près, mais **la parler, c'est une autre histoire**, surtout en plein combat de boss. Et parfois, des coéquipiers
passent à une langue que tu ne comprends pas du tout.

Polyglotte se place entre ton micro et Discord :

- **Tu parles ta langue.** Tes coéquipiers entendent la traduction, **avec ta propre voix**, dans Discord comme
  d'habitude.
- **Ils parlent la leur.** Tu lis ce qu'ils disent, traduit, dans une fenêtre de sous-titres à côté du jeu, et tu
  peux aussi l'entendre doublé dans ton casque.

Pas de bot, pas d'intégration à Discord, rien à installer pour tes coéquipiers. Le moteur est le modèle
[Gemini Live Translate](https://ai.google.dev/gemini-api/docs/live-api/live-translate) de Google, un interprète
simultané qui traduit la voix en continu.

## Fonctionnalités

- **Traduction dans les deux sens.** « Ma voix » (sortant) et « Les autres » (entrant) sont deux sessions
  indépendantes, chacune avec sa langue cible, qui s'activent et se coupent séparément.
- **Ta propre voix.** Le modèle reproduit la voix de la personne qui parle : aucune voix à choisir ni à entraîner.
- **Trois modes pour ta voix** : **Traduire**, **Direct** (ta vraie voix, à faible délai, quand tu veux parler la
  langue toi-même) et **Muet**.
  - **Repli automatique.** Si la traduction n'est plus disponible (connexion perdue, erreur de l'API), Polyglotte
    passe en Direct pour que tu restes joignable, affiche la cause et revient en Traduire dès que ça repart.
  - **Des sons dans ton casque** annoncent chaque changement de mode, manuel ou automatique : tu sais toujours si ta
    vraie voix part. Ces sons ne partent jamais dans Discord.
- **Capture de Discord seul.** Seul le son de Discord est traduit, jamais la musique ou les sorts du jeu (capture
  par processus sous Windows, « process tap » Core Audio sous macOS).
- **Fenêtre de sous-titres** avec la traduction, le texte d'origine et la langue détectée ; tes propres phrases y
  apparaissent aussi, dans une autre couleur, pour vérifier ce qui a été dit à ta place. Taille de police réglable,
  toujours au premier plan, copier et effacer, et un **mode compact** (sans bordure, semi-transparent, dernières
  lignes seulement).
- **Doublage optionnel** : entends la traduction de tes coéquipiers dans ton casque, avec son propre volume.
- **Curseur « Voix originales »** : baisse les voix d'origine de tes coéquipiers dans Discord pour entendre surtout la
  traduction, qui reçoit toujours leur voix entière. Sous Windows, Discord est baissé dans le mélangeur de volume et
  restauré à la fermeture de Polyglotte ; sous macOS, Discord est coupé et rejoué dans ton casque au volume choisi.
- **Raccourcis clavier globaux** pour Muet et Traduire ↔ Direct, réglables.
- **Compteur de coût** : coût de la session en direct et cumul.
- **Tu ne paies que la parole.** Une porte de bruit (avec pré-roll et queue pour ne pas couper les mots) n'envoie
  rien quand personne ne parle ; les sessions inactives se ferment toutes seules.
- **Mise en route guidée** : un assistant vérifie ta clé, trouve le câble virtuel, te fait choisir micro et casque
  avec des vumètres en direct, et te fait entendre ta voix traduite avant de passer en jeu.
- **Interface en français et en anglais**, modifiable à tout moment.
- **Ta propre clé API Gemini.** Pas de compte, pas de serveur, pas de télémétrie : l'appli parle directement à Google.

<details>
<summary><b>Plus de captures</b></summary>
<br>

| Repli automatique en Direct | Assistant de premier lancement | Paramètres |
| :---: | :---: | :---: |
| <img src="docs/images/fallback.png" alt="Repli en mode Direct avec la cause affichée" width="260"> | <img src="docs/images/wizard.png" alt="Assistant, étape du câble virtuel" width="300"> | <img src="docs/images/settings.png" alt="Fenêtre des paramètres" width="290"> |

Le mode compact, à poser sur le jeu :

<img src="docs/images/compact.png" alt="Sous-titres en mode compact" width="440">

L'interface en anglais :

<img src="docs/images/main-en.png" alt="Fenêtre principale en anglais" width="300">

</details>

## Fonctionnement

```mermaid
flowchart LR
    subgraph out["Ma voix"]
        mic([Micro]) --> gate1[Porte de bruit] --> gem1{{"Gemini Live Translate<br/>→ langue des coéquipiers"}}
        gem1 --> sw["Aiguillage<br/>Traduire · Direct · Muet"]
        mic -.->|"mode Direct / repli"| sw
        sw --> cable["Câble virtuel<br/>VB-CABLE · BlackHole"] --> dmic([Micro de Discord])
    end
    subgraph in["Les autres"]
        dis([Son de Discord seul]) --> gate2[Porte de bruit] --> gem2{{"Gemini Live Translate<br/>→ ta langue"}}
        gem2 --> subs[Fenêtre de sous-titres]
        gem2 -.->|optionnel| dub([Voix doublée dans ton casque])
    end
```

- Ton micro ne va jamais directement dans Discord : Discord écoute un **câble audio virtuel**, et c'est Polyglotte
  qui décide de ce qui y part (la traduction, ta vraie voix en mode Direct, ou rien).
- La traduction entrante n'écoute **que Discord**. Les voix d'origine de tes coéquipiers t'arrivent toujours par
  Discord, au niveau réglé par le curseur **Voix originales** (plein volume par défaut).
- La traduction est continue, comme un interprète simultané : elle n'attend pas la fin de ta phrase, mais il lui faut
  un peu de contexte (voir les [limites](#limites-connues)).

Plus de détails pour les développeurs : [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) (en anglais).

## Installation

Il te faut une **clé API Gemini** ([voir plus bas](#obtenir-une-clé-api-gemini)) et un **câble audio virtuel**
gratuit.

### Windows

Configuration : Windows 11 (x64).

Windows 10 : non testé ; la capture de Discord (sens entrant) repose sur la capture audio par processus (Windows
build 20348 ou plus récent), qui peut être indisponible — la traduction sortante devrait quand même fonctionner.

1. **Installe VB-CABLE** (gratuit) depuis [vb-audio.com/Cable](https://vb-audio.com/Cable/) : décompresse le
   « VB-CABLE Driver Pack », clic droit sur `VBCABLE_Setup_x64.exe` → *Exécuter en tant qu'administrateur* →
   *Install Driver*, puis redémarre Windows s'il le demande.
   > ⚠️ **L'installeur de VB-CABLE peut faire du câble le périphérique de lecture ou d'enregistrement par défaut de
   > Windows**, et tu n'entends alors plus rien. L'assistant de Polyglotte le détecte ; pour corriger : Paramètres
   > Windows → Système → Son, choisis ton casque habituel en sortie et ton vrai micro en entrée.
2. **Télécharge** `Polyglotte-win-x64.zip` depuis la [dernière version](https://github.com/Sorok-Dva/polyglotte/releases/latest)
   et décompresse-le où tu veux (par exemple `Documents\Polyglotte`). Rien à installer : c'est un seul
   `Polyglotte.exe`.
3. **Lance `Polyglotte.exe`.** L'exe n'est pas signé : SmartScreen peut afficher « Windows a protégé votre
   ordinateur ». Clique sur *Informations complémentaires* → *Exécuter quand même*.
4. **Suis l'assistant de premier lancement** : clé API, vérification de VB-CABLE, micro et casque, petit essai dans
   ton casque.
5. **Règle Discord** : *Paramètres utilisateur → Voix et vidéo* :
   - **Périphérique d'entrée** : `CABLE Output (VB-Audio Virtual Cable)`
   - **Mode d'entrée** : **Détection de la voix** (Polyglotte n'envoie du son que quand il y a quelque chose à dire),
     avec **« Déterminer automatiquement la sensibilité d'entrée » désactivé** et un **seuil bas**
   - **Désactive la suppression du bruit (Krisp), l'annulation de l'écho et le contrôle automatique du gain** : ils
     peuvent couper le début et la fin de la voix traduite (c'est une voix de synthèse, déjà propre)
   - **Périphérique de sortie** : ton casque, comme d'habitude.

Paramètres et journaux : `%APPDATA%\Polyglotte`. Pour désinstaller, supprime le dossier de l'appli (et celui-là).

### macOS

Configuration : macOS 14.2 ou plus récent, Mac Apple Silicon.

1. **Installe BlackHole 2ch** (gratuit, open source) :
   ```sh
   brew install blackhole-2ch
   ```
   ou télécharge-le sur [existential.audio/blackhole](https://existential.audio/blackhole/). **Redémarre ton Mac**
   ensuite, pour que « BlackHole 2ch » apparaisse parmi les périphériques audio.
2. **Télécharge** `Polyglotte-macos-arm64.zip` depuis la [dernière version](https://github.com/Sorok-Dva/polyglotte/releases/latest),
   décompresse-le et place `Polyglotte.app` dans le dossier Applications.
3. **Premier lancement (Gatekeeper).** L'appli est signée ad hoc, sans notarisation Apple : macOS la bloque d'abord.
   - ouvre-la une fois, puis va dans **Réglages Système → Confidentialité et sécurité** et clique sur
     **Ouvrir quand même** à côté de Polyglotte ;
   - ou, dans le Terminal :
     ```sh
     xattr -dr com.apple.quarantine /Applications/Polyglotte.app
     ```
4. **Accorde les autorisations** quand macOS les demande :
   - **Micro**, pour traduire ta voix ;
   - **Capture audio** (Réglages Système → Confidentialité et sécurité → *Enregistrement de l'écran et de l'audio
     du système*, section « Enregistrement audio du système uniquement »), pour entendre Discord.

   En cas de refus par erreur, réactive Polyglotte à cet endroit.
5. **Suis l'assistant**, puis **règle Discord** : *Réglages → Voix et vidéo → Périphérique d'entrée* =
   **BlackHole 2ch**, *Mode d'entrée* = **Détection de la voix** avec « Déterminer automatiquement la sensibilité
   d'entrée » **désactivé** et un **seuil bas**, sortie = ton casque. Pour de meilleurs résultats, **désactive aussi la
   suppression du bruit (Krisp), l'annulation de l'écho et le contrôle automatique du gain** : ils peuvent couper le
   début et la fin de la voix traduite.

> L'appli étant signée ad hoc, macOS peut redemander les autorisations après une mise à jour. Si une autorisation
> semble bloquée, retire Polyglotte de la liste dans Confidentialité et sécurité, puis ajoute-la de nouveau.

Paramètres : `~/Library/Application Support/Polyglotte` ; journaux : `~/Library/Logs/Polyglotte` ; la clé API est
dans ton trousseau de session.

### Langue de l'interface

L'interface s'ouvre en français. Passe en anglais à tout moment avec le bouton **FR | EN** de la barre de titre de la
fenêtre principale ou de l'assistant.

## Obtenir une clé API Gemini

1. Va sur [Google AI Studio → API keys](https://aistudio.google.com/apikey) et connecte-toi avec un compte Google.
2. Crée une clé, copie-la et colle-la dans l'assistant de Polyglotte, qui la teste aussitôt.
3. Facultatif : active la facturation sur le projet Google Cloud de la clé pour passer à l'offre payante (voir
   [Coût](#coût)).

La clé est chiffrée (DPAPI sous Windows) ou rangée dans ton trousseau (macOS). Tu peux la remplacer plus tard dans
les paramètres.

## Raccourcis clavier

Ils sont globaux (ils marchent aussi quand le jeu a le focus) et se changent dans les paramètres (⚙).

| Action | Windows | macOS |
| --- | --- | --- |
| Muet ↔ retour au mode précédent (ton « micro coupé » d'urgence) | <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>M</kbd> | <kbd>Ctrl</kbd>+<kbd>Option</kbd>+<kbd>M</kbd> |
| Traduire ↔ Direct | <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>D</kbd> | <kbd>Ctrl</kbd>+<kbd>Option</kbd>+<kbd>D</kbd> |

Chaque bascule joue son petit son dans ton casque.

## Coût

Polyglotte est gratuit ; l'API Gemini est facturée par Google sur ta clé.

- **Offre payante** : environ **0,037 $ par minute de parole** et par sens (0,0053 $/min d'audio envoyé +
  0,0315 $/min d'audio reçu), soit environ 2,20 $ pour une heure de parole ininterrompue.
- **Presque rien n'est facturé pendant les silences** : la porte de bruit n'envoie rien quand personne ne parle, et
  l'usage cesse d'être compté (mesuré). Seule exception, la **queue de parole** : après chaque phrase, Polyglotte
  envoie encore **2 secondes de silence numérique**, car le modèle garde les derniers mots tant qu'il ne reçoit pas
  d'audio après eux (sans elle, « ok ça marche » perdrait « marche » jusqu'à ta phrase suivante). Cela ajoute environ
  2 s × 0,037 $/min ≈ **0,0012 $ par phrase**, et par sens.
- Exemple : une soirée où tu parles 20 minutes et où tes coéquipiers parlent 40 minutes au total coûte environ
  60 × 0,037 $ ≈ **2,20 $**.
- **Offre gratuite** : Google propose une offre gratuite avec des limites de débit, mais **Google peut alors utiliser
  ce que tu envoies pour améliorer ses produits**. Coche « Offre gratuite » dans les paramètres pour que le compteur
  affiche 0 $.
- Le compteur affiche la session en cours et un cumul, calculés à partir de l'usage renvoyé par l'API.
- La traduction entrante est facturée pour son audio de sortie même si tu ne lis que les sous-titres : Gemini renvoie
  toujours la traduction parlée.

Ces tarifs sont ceux publiés par Google au moment de l'écriture et peuvent changer : vérifie la
[page des tarifs de Google](https://aistudio.google.com/docs/pricing).

## Limites connues

- **Délai.** La traduction commence environ **1 à 2,5 secondes** après le début de ta phrase (plus si la phrase est
  longue). C'est inhérent à l'interprétation simultanée : le modèle a besoin d'un peu de sens avant de traduire.
  Pour les annonces urgentes (« stack ! », « cours ! »), passe en **Direct** (<kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>D</kbd>).
- **Modèle en preview.** `gemini-3.5-live-translate-preview` est une préversion : son comportement, sa qualité, ses
  limites et son prix peuvent changer.
- **La voix reproduite peut dériver** : après un long silence la voix peut changer, le genre peut être faux, et quand
  plusieurs personnes s'enchaînent vite le modèle peut rester bloqué sur une voix.
- **Pas d'identification de qui parle** dans le sens entrant : Discord donne un seul flux mélangé, les sous-titres ne
  disent donc pas qui a parlé.
- **Versions non signées** : SmartScreen (Windows) et Gatekeeper (macOS) avertissent au premier lancement.
- macOS : Apple Silicon uniquement.

## Problèmes connus

- **Délai d'interprétation** d'environ 1 à 2,5 s (voir [plus haut](#limites-connues)) : passe en Direct pour les
  annonces urgentes.
- Après une **panne réseau**, quelques secondes de parole peuvent être perdues avant le passage automatique en Direct.
- Les **micros** dont le format partagé Windows n'est ni du PCM 16 bits ni du flottant 32 bits ne sont pas pris en
  charge (rare).
- Tout périphérique dont le nom contient « CABLE » ou « VB-Audio » n'est jamais proposé comme micro ou casque.
- Une ligne de sous-titre partiellement affichée peut rester après un changement de paramètres (cosmétique).
- Un raccourci clavier invalide est ignoré sans message.
- macOS : changer la fréquence d'échantillonnage d'un périphérique dans Configuration audio et MIDI pendant que
  Polyglotte tourne peut demander un redémarrage de l'appli.
- macOS : retirer l'autorisation de capture audio pendant que Polyglotte tourne peut ne pas mettre à jour l'état de
  Discord avant un redémarrage.
- macOS : après un changement de disposition du clavier, relance Polyglotte pour que les raccourcis la suivent.
- L'autotest en ligne de commande (`--selftest`) et les journaux sont en français.
- **Les sous-titres seuls coûtent aussi l'audio de sortie** : Gemini renvoie toujours la traduction parlée, même
  sans doublage.
- *Astuce (suggestion non testée) :* si la voix traduite paraît hachée dans Discord, essaie de désactiver la
  suppression de bruit de Discord sur l'entrée du câble virtuel.

## Confidentialité et consentement

- **Ton audio part chez Google.** Quand quelqu'un parle, l'audio (le tien et celui de Discord) est envoyé à l'API
  Gemini et traité selon les [conditions de Google](https://ai.google.dev/gemini-api/terms). Avec l'offre gratuite,
  Google peut s'en servir pour améliorer ses produits.
- **Préviens tes coéquipiers.** Ils entendent une traduction automatique qui reproduit ta voix, et leurs voix sont
  envoyées à Google et peut-être reproduites dans ton casque. Dis à ta guilde ou ton équipe que tu utilises une
  traduction vocale.
- **Ta clé API** est chiffrée avec DPAPI (Windows, ton compte utilisateur) ou rangée dans ton trousseau (macOS),
  envoyée uniquement dans un en-tête de requête, et jamais écrite dans les journaux.
- **Rien n'est enregistré.** Aucun audio ni aucune transcription n'est jamais écrit sur le disque ; les sous-titres
  disparaissent à la fermeture. Les journaux ne contiennent ni audio ni clé.
- Pas de télémétrie, pas de statistiques, pas de serveur à nous : Polyglotte ne parle qu'à l'API Gemini de Google.

## Compiler depuis les sources

### Windows

Prérequis : [SDK .NET 8](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
git clone https://github.com/Sorok-Dva/polyglotte.git
cd polyglotte
dotnet build Polyglotte.sln
dotnet test Polyglotte.sln
dotnet run --project src/Polyglotte.App
./scripts/publish-win.ps1    # dist/Polyglotte-win-x64.zip
```

### macOS

Prérequis : Apple Silicon, macOS 14.2+, Xcode 16 ou plus récent (Swift 6), SDK .NET 8.

```sh
git clone https://github.com/Sorok-Dva/polyglotte.git
cd polyglotte
./scripts/build-mac.sh --test   # bibliothèque native Swift + solution .NET + tests
./scripts/publish-mac.sh        # dist/Polyglotte.app et dist/Polyglotte-macos-arm64.zip (signature ad hoc)
```

`Polyglotte --selftest` vérifie la partie audio (périphériques, sons, micro, capture de Discord) sans appeler l'API.

## Feuille de route

Des idées, pas des promesses :

- Indiquer qui parle dans les sous-titres entrants, si l'audio le permet.
- D'autres langues d'interface (et suivre la langue du système par défaut).
- Linux (il faut un équivalent de la capture par application pour PipeWire).
- Des versions signées et notarisées.

Les suggestions sont bienvenues dans les [issues](https://github.com/Sorok-Dva/polyglotte/issues).

## Contribuer

Rapports de bugs, essais sur d'autres configurations, traductions et pull requests sont les bienvenus. Lis d'abord
[CONTRIBUTING.md](CONTRIBUTING.md) (environnement de développement, tests, convention de commits et règles de
sécurité que toute modification doit respecter) et le [code de conduite](CODE_OF_CONDUCT.md). Problèmes de sécurité :
voir [SECURITY.md](SECURITY.md).

Une question, une idée, ou juste envie de discuter avec d'autres joueurs ? Rejoins la **[communauté Discord](https://discord.gg/5DsgkEPMwW)**.

<p>
<a href="https://discord.gg/5DsgkEPMwW"><img src="https://img.shields.io/badge/Rejoindre%20le%20Discord-5865F2?style=for-the-badge&logo=discord&logoColor=white" alt="Rejoindre le Discord"></a>
</p>

## Soutenir le projet

Polyglotte est gratuit et open source, édité par **Sorokdva Labs**, un petit studio logiciel indépendant.
S'il vous aide, toi et ton équipe, à vous comprendre, tu peux soutenir son développement. Les dons financent le temps
de développement, le matériel de test (casques, un Mac, des PC Windows) et les coûts de l'API Gemini pendant les
essais.

<p>
<a href="https://github.com/sponsors/Sorok-Dva"><img src="https://img.shields.io/badge/Sponsor%20sur%20GitHub-ea4aaa?style=for-the-badge&logo=githubsponsors&logoColor=white" alt="Sponsor sur GitHub"></a>
<a href="https://buymeacoffee.com/sorokdva"><img src="https://img.shields.io/badge/Offrir%20un%20caf%C3%A9-FFDD00?style=for-the-badge&logo=buymeacoffee&logoColor=black" alt="Offrir un café"></a>
<a href="https://www.paypal.biz/sorokdvalabs"><img src="https://img.shields.io/badge/PayPal-00457C?style=for-the-badge&logo=paypal&logoColor=white" alt="Faire un don avec PayPal"></a>
</p>

Aucune obligation : une ⭐ sur le dépôt, un rapport de bug ou un mot à un ami qui joue en plusieurs langues aident
aussi beaucoup. Merci !

Au premier lancement, une fenêtre « À propos » présente ces liens (elle reste disponible via le bouton ⓘ) :

<img src="docs/images/credits-en.png" alt="Fenêtre À propos : crédits, liens du projet, contribuer, Discord et dons" width="400">

## Avertissement

Polyglotte est un projet indépendant. Il n'est **ni affilié à Discord Inc. ou à Google LLC, ni approuvé ou sponsorisé
par eux**. Discord est une marque de Discord Inc. ; Gemini et Google sont des marques de Google LLC. VB-CABLE est un
produit de VB-Audio Software ; BlackHole est un produit d'Existential Audio Inc. Toutes les marques appartiennent à
leurs propriétaires respectifs.

## Licence

Distribué sous [licence MIT](LICENSE). Édité par Sorokdva Labs.
