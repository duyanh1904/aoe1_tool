# AoE Unit Tool

AoE Unit Tool is a Windows desktop editor for the classic *Age of Empires: The Rise of Rome*. Use it to place an army in a scenario, create a custom unit, change how aggressively the computer plays, or adjust how many units you can select at once. The interface is in Vietnamese. The steps below include the button labels you will see on screen.

## Run the tool

1. Locate your Rise of Rome installation. The game folder contains `Empiresx.exe` and `data2\empires.dat`.
2. Copy the included `AoeUnitTool.exe` into the game folder or a subfolder up to two levels below it. On startup, the tool checks its own folder, then its parent and grandparent, for the game files.
3. Double-click `AoeUnitTool.exe`. You can also drag a scenario file onto the executable to open it directly.

## Place units in a scenario

**Save overwrites the open scenario.** To preserve the original, make a copy of your `.scx` or `.scn` file and open the copy.

1. In the first tab, open the scenario, select the player who will own the units, and search for a unit by name.
2. Set the quantity, spacing, and facing direction. Choose a spot near the player's largest group, click a point on the map, or drag a rectangle to define a placement area.
3. Click **Xem trước trên bản đồ** to preview the positions. Click **Thêm vào danh sách thay đổi** to add that batch to the list of pending changes.
4. Repeat for other units or players. Click **Lưu** to write the queued changes to the open file.

## Edit or create a unit

The second tab edits `data2\empires.dat`. Changes apply across civilizations and affect every game that uses that file. Close the game and back up `data2\empires.dat` and `language.dll` before editing. The tool writes these files in place.

Select a unit to edit its hit points, attack, armor, speed, training cost, or graphics. To create a separate unit, select a base unit and click **Tạo quân MỚI từ quân này**. After editing, click **Áp dụng** to apply the values, then **Lưu empires.dat** to write them to disk. If you set a custom display name, close other instances of the tool so it can update `language.dll`.

Scenarios containing custom units require the matching `empires.dat`. Save the unit definitions before opening the scenario in the game's editor, which can discard units with unknown IDs. A cloned unit has its own ID and does not inherit its base unit's technology upgrades.

## AI and selection settings

| Tab | What it changes | How to restore the original |
| --- | --- | --- |
| **3. Tính cách máy (AI)** | Applies an aggression preset to the built-in AI personality files in `data2\*.per`. Start a new game to see the change. | Apply level 0 to restore the originals from `data2\per_goc\`. |
| **4. Số quân chọn cùng lúc** | Changes the selection limit from the default of 25 to a value from 1 to 127. Close the game before applying. This feature requires a recognized Rise of Rome 1.0a `Empiresx.exe`. | Click **Khôi phục** to restore the copy saved as `Empiresx.exe.goc`. |

In tab 3, **4 - Săn tìm đối thủ** gives land units three roles: a group of 1–2 scouts, up to three attack groups of 4–12, and a small home guard. Scouts can discover enemies before the first attack. The timing and target depend on available troops, terrain, diplomacy, and the game AI.

For a scenario with an embedded personality, select the preset and the enemy player, then click **Chọn scenario và tạo bản sao với AI của phe này…**. Choose the source map and a new filename, then start a fresh game with that copy. This action edits only the selected player's existing personality in supported classic scenarios; it works independently of the global **Áp dụng** button.

## Technology and how it works

AoE Unit Tool is a C# desktop application built on .NET Framework. Windows Forms provides the four editor tabs, and `System.Drawing` renders the terrain, units, and placement previews. The tool edits local game files. A scenario records **where each unit is placed and who owns it**. The shared `empires.dat` file defines **what each unit type can do**. Moving a swordsman in one scenario affects that map alone. Changing the swordsman's hit points in the unit database affects every game that loads that database.

### From scenario file to placement preview

1. **Read the map.** A supported scenario has an uncompressed header and a body compressed with raw DEFLATE. The reader decompresses the body, locates the terrain grid and eight player unit lists, and checks their structure. Each placed object has its own ID, a unit type ID, coordinates, and a facing direction. [Scenario reader](src/ScenarioFile.cs)
2. **Find room for the units.** The placement algorithm tests grid positions at the requested spacing, starting with candidates nearest the chosen center. It checks terrain and existing objects, treating buildings and trees as rectangles and moving units as circles. For automatic placement, it finds the 17-by-17-tile area containing the most eligible units. If only part of a batch fits, the preview shows the positions it found. [Placement algorithm](src/Placement.cs)
3. **Preview and save.** The map draws proposed positions before the user adds them to the pending changes. On save, the editor assigns fresh object IDs, rebuilds the player lists and updates the next-ID counter. It copies the surrounding scenario data, compresses the body, and reopens a temporary output file to check that it can be read before replacing the original. [Map view](src/MapView.cs) · [Save workflow](src/MainForm.cs) · [Scenario writer](src/ScenarioFile.cs)

### Unit definitions and display names

The unit editor decompresses the Rise of Rome `VER 3.7` database and reads the unit records for each civilization. **Apply** updates those records in memory. **Save** serializes and compresses them back to `empires.dat`. Cloning copies the source record in each civilization that has it and assigns a new type ID. A scenario stores that ID, which is why sharing a scenario with custom units also requires sharing its matching database. [Unit database reader and writer](src/DatFile.cs)

In-game display names are stored separately. A unit record holds a numeric string ID, which the tool looks up in the game's language DLLs. For a custom name, it uses the Windows resource API to update the corresponding string-table block in `language.dll` while preserving the other names in that block. [Language resource handling](src/Common.cs)

### AI behavior and the selection limit

The AI tab edits *strategic numbers* in the game's text-based personality files. Each preset changes settings such as the number of attack groups, their maximum size, and the delay between attacks. The selection tab modifies the recognized Rise of Rome 1.0a executable on disk. It adjusts both the selection limit and the storage used to hold selected units. The game uses the new limit the next time it starts. [AI presets](src/AiPersonality.cs) · [Selection settings](src/SelectionPatch.cs)

## Build from source

1. On Windows, open the repository folder that contains `build.bat` and `src` in File Explorer. Type `powershell` in the address bar and press Enter to open a shell in that folder.
2. Check that the .NET Framework 4.x C# compiler is available. The following command should return `True`.

   ```powershell
   Test-Path "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
   ```

3. Run the build script. It compiles the Windows Forms application from `src\*.cs` and replaces the bundled `AoeUnitTool.exe` in the same folder.

   ```powershell
   .\build.bat
   ```

4. Look for `Built AoeUnitTool.exe` in the output. If the repository is inside the game folder as described in [Run the tool](#run-the-tool), launch the new build directly. Otherwise, copy it into the game folder and launch it there.

   ```powershell
   .\AoeUnitTool.exe
   ```
