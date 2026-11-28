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
