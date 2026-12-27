# The Results page

Everything made, newest first, saved to this PC as it comes.

**Code:** `Src/Modelr.App/ViewModels/ResultsViewModel.cs`, `Views/ResultsView.axaml`. Saving is `ResultKeeper` and `ResultFiles`: [../pc-files.md](../pc-files.md).

**Choose folder...** first. Until then results stay on the Mac.

| Button | Does | The file here | On the Mac |
|---|---|---|---|
| Open, Show | Opens it, or its folder | | |
| Use in... | Opens another tool with it as the input | | |
| Remove | Takes it off this list | Stays | Stays |
| Delete on Mac | | Stays | Deleted |
| Clear list | Remove, for all | Stays | Stays |
| Free up the Mac... | Asks, then deletes there what is saved here | Stays | Deleted |

**Only on this PC** means it is gone from the Mac: it can't go into another tool without being sent again.

## Rules

- Nothing is overwritten: a second `fox.png` becomes `fox-2.png`.
- **One way only.** A file deleted or renamed in the folder goes from the list, and isn't downloaded again.
- Files something else put in the folder are never shown or touched.
- If a job's folder is gone, its result goes to the results folder, and a message says so.
