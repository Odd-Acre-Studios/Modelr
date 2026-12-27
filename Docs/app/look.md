# How the app looks and is built

Avalonia 12 with CommunityToolkit.Mvvm. **Code:** `Src/Modelr.App`. Styles are in `App.axaml`.

## The look: Darkroom

- A dark studio where the work is the brightest thing on screen. One blue, `#2563EB`, for actions and where you are.
- Each module has a small color (`ModuleTint`), on its results, jobs and in the rail. One it doesn't know is gray, so a new module needs nothing here.
- A side rail: the pages, the tools, and the Mac in short.
- Inter for text and Space Grotesk for titles, both under the SIL Open Font License.

To see every page: `MODELR_SCREENSHOTS=<folder>`, and run the test `EveryPageShowsWithSomethingOnIt`.

## The code

- `Services/AppHost.cs` makes every part by hand and passes them in. Tests pass fakes.
- View models gather and show. What is done is in [Modelr.Client](../client.md), and what is said is decided there or in Core.
- The window must never freeze: nothing slow on its thread, and changes drawn in batches. The log says "the window was busy" when it did for over 2 seconds.
- Anything unexpected on a screen is logged and shown, and the app goes on.

## Adding a button

1. Write what it does in `Modelr.Client`, with a test.
2. Add a `[RelayCommand]` that calls it, and the button with an `x:Name`.
3. Click it in a test in `Tests/Modelr.App.Tests`: `ui.Click("PauseButton")`. `ConventionTests` fails if no test does.
4. Say what it does on that page's doc, and add the command if it makes sense: [../cli/internals.md](../cli/internals.md).
