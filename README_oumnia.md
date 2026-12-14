
Hi team! My work is on GitHub, branch "oumnia":
squat and jump detection using the webcam (Unity + MediaPipe BlazePose).

HOW TO OPEN THE PROJECT

1. Install Unity 6.7 LTS (6000.7.0f1) with the iOS Build Support module (via Unity Hub).
2. With GitHub Desktop, clone the repo Game_APP_jumping, then switch to the branch "oumnia".
3. Download com.github.homuler.mediapipe-0.16.2.tgz (276 MB, too big for GitHub):
   https://github.com/homuler/MediaPipeUnityPlugin/releases
   Do NOT take the .unitypackage, it has no iOS library.
   Put the .tgz in the project's Packages folder, next to manifest.json.
4. In Unity Hub: Projects > Add > select the repo folder. The first load takes several minutes.
5. If Unity shows "Security Conflict": Edit > Project Settings > Package Manager > tick "Advanced" > "Any Signature Status" > Apply. Then reopen the project.
6. Open the scene:
   Assets/Samples/MediaPipe Unity Plugin/0.16.2/Official Solutions/Scenes/Pose Landmark Detection/
   Pose Landmark Detection (the scene). Press Play (webcam, full body visible).

THE KEY SCRIPT
SquatJumpDetector.cs (same folder as the scene) fires two events:
SquatJumpDetector.OnSquat and SquatJumpDetector.OnJump.
Subscribe to them to control the character.

IMPORTANT
Work on your own branch, and never push the .tgz file to GitHub.