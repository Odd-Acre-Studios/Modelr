# The Prints page

What to print on the 3D printer, what was printed, and how it went. Printing stays in Bambu Studio. It works without the Mac.

**Code:** `Src/Modelr.Client/Prints` (`PrintList` keeps it all), `Src/Modelr.App/ViewModels/Prints`, `Src/Modelr.App/Views/PrintsView.axaml`,
`Src/Modelr.Platform/BambuStudio.cs`. **Tests:** `PrintListTests`, `PrintsTests`.

## Using it

1. **Add files...**, or drop them on the page: 3MF, STL, STEP or OBJ. Modelr keeps its own copy, so the download can be deleted.
2. Fill in where it came from, the settings to print it at, and notes. They are saved as you type.
3. **Open in Bambu Studio**, and print it from there.
4. Say how it goes. Modelr doesn't hear from the printer yet.

| Button | Does |
|---|---|
| Printing now | Moves it to **Printing**, and notes when |
| It worked, It failed | Moves it to **Printed**, and adds a line to its history |
| Print again | Back to **To print**, last. Its history stays |
| Move to top | Prints it before the others |
| Remove... | Asks, then deletes it with its notes and Modelr's copy. The file it was added from stays |

Searching looks through all three lists: names, notes, settings, links, and what the file says it is.

## Things to know

- Bambu Studio opens Modelr's copy. A 3MF saved there keeps its settings for next time. From an STL, Studio makes a new project: save that
  where you like and add it.
- A 3MF from MakerWorld says its title and designer, which are shown. It doesn't say its web address, so the link is typed.
- Only web addresses are opened from the link. Windows would run a program named there.
- Bambu Studio is started by name, from its usual folder in Program Files: Windows may have another program for these files.
- The list is typed by hand and kept nowhere else. One that is damaged is left as it is and said, never replaced: [../pc-files.md](../pc-files.md).
