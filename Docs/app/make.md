# The Make page

Choose a tool on the left, fill in its form, and click **Make it**.

**Code:** `Src/Modelr.App/ViewModels/MakeViewModel.cs`, `Views/MakeView.axaml`. What the button does is `Making`: [../client.md](../client.md).

| On the form | |
|---|---|
| The prompt | One per line, for several. Each is its own job |
| A file | A result on the Mac, or **From this PC...**. It is sent when you click Make it, not before. Some take **A folder...** too, zipped and sent again each time |
| File name | Left empty, the suggested one is used. **Use this name** puts it in the box to change |
| MODEL | Which AI model, when there are several. Remembered for each tool |
| Save to, on this PC (optional) | Remembered for each tool. Empty: the results folder |
| How many of each | 1 to 100 |

**Example:** the prompt `a red fox` and, on the next line, `a blue whale`, with 3 of each, makes 6 pictures: `red-fox`, `red-fox-2` and so on.

A tool that isn't set up shows what it would install and how much it downloads, with **Set it up**. How that goes is on the Queue page.

Beside the form is what is being made, what is next, and the newest results. The **x** and **Clear** only tidy that list.

What each tool takes: [../modules/README.md](../modules/README.md).

## Things to know when changing it

- The form is built from the module's description. The app has no code for any one module.
- Reading the modules again must not wipe what was typed: forms are compared by what they ask for, not by object.
