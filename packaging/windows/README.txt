Polyglotte {VERSION} — Windows (x64)
====================================

FRANÇAIS
--------
Polyglotte traduit ta voix sur Discord en temps réel (par exemple français →
anglais) et te traduit ce que disent les autres (allemand, polonais… → français).

Installation
1. Installe le pilote VB-CABLE (gratuit) : https://vb-audio.com/Cable/
   (« VB-CABLE Driver Pack », clic droit sur VBCABLE_Setup_x64.exe → Exécuter en
   tant qu'administrateur), puis redémarre le PC.
2. Décompresse ce zip où tu veux (par ex. Documents\Polyglotte).
3. Lance Polyglotte.exe. Windows SmartScreen peut afficher « Windows a protégé
   votre ordinateur » (l'appli n'est pas signée) : « Informations
   complémentaires » → « Exécuter quand même ».
4. L'assistant de premier lancement te guide : clé API Gemini (gratuite sur
   https://aistudio.google.com/apikey), VB-CABLE, micro et casque, essai, puis
   Discord (Paramètres › Voix et vidéo › Périphérique d'entrée = « CABLE Output
   (VB-Audio Virtual Cable) »).
5. Dans Discord (Voix et vidéo), pour ne pas couper le début et la fin de ta
   voix traduite : Détection de la voix avec « Déterminer automatiquement la
   sensibilité d'entrée » désactivé et un seuil bas ; désactive la suppression
   du bruit (Krisp), l'annulation de l'écho et le contrôle automatique du gain.

Aucune installation : pour désinstaller, supprime le dossier. Paramètres et
journaux : %APPDATA%\Polyglotte (journaux dans le sous-dossier logs).

ENGLISH
-------
Polyglotte translates your Discord voice in real time (for example French →
English) and translates what your teammates say (German, Polish… → your language).

Setup
1. Install the VB-CABLE driver (free): https://vb-audio.com/Cable/
   ("VB-CABLE Driver Pack", right-click VBCABLE_Setup_x64.exe → Run as
   administrator), then restart the PC.
2. Unzip this archive anywhere (e.g. Documents\Polyglotte).
3. Run Polyglotte.exe. Windows SmartScreen may say "Windows protected your PC"
   (the app is not signed): "More info" → "Run anyway".
4. The first-run wizard guides you: Gemini API key (free at
   https://aistudio.google.com/apikey), VB-CABLE, mic and headset, a trial,
   then Discord (Settings › Voice & Video › Input device = "CABLE Output
   (VB-Audio Virtual Cable)").
5. In Discord (Voice & Video), so the start and end of your translated voice
   are not cut: Voice Activity with "Automatically determine input
   sensitivity" off and a low threshold; turn off Noise Suppression (Krisp),
   Echo Cancellation and Automatic Gain Control.

Nothing is installed: to uninstall, delete the folder. Settings and logs:
%APPDATA%\Polyglotte (logs in its logs subfolder).

https://github.com/Sorok-Dva/polyglotte
