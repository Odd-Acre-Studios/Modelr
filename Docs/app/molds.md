# The Molds page

Makes a pottery mold to 3D print: 11 pieces that fold in on themselves, so the mold comes out of a pot whose opening is narrower
than its middle. Clay goes around the outside. It works without the Mac.

**Code:** `Src/Modelr.Molds` (reading shapes, making, saving), `Src/Modelr.App/ViewModels/Molds`, `Src/Modelr.App/Views/MoldsView.axaml`. The
geometry is MoldKit, in `Molds/src/MoldKit`: [../dev/moldkit.md](../dev/moldkit.md). **Tests:** `Modelr.Molds.Tests`, `MoldsTests`.

## Using it

1. Choose the shape: **A ball, cut flat** with a width and height, or **From a file**.
2. Type what your clay shrinks, such as 12. The mold is made that much bigger: for a pot 160 mm wide inside once fired, a 182 mm mold.
3. **Make the mold**. It takes some seconds, and **Cancel** stops it.
4. **Add to prints** puts two fit test pieces and the whole mold on the [Prints page](prints.md), with how to take it out as its notes. **Save
   files...** makes a new folder instead.
5. Print the fit test first. One piece should slide into the other by hand. If it doesn't, change the **Rail gap** under **Advanced** and make it again.

| File | Must be |
|---|---|
| STL | Round, solid, and standing upright with Z up. It doesn't say its unit: that is guessed, shown and can be changed |
| CSV | Lines of `height,radius` in mm, from the foot up, such as `12.5,40`. Lines that start with a letter are skipped |

## Things to know

- Every mold is put together and taken apart by the computer: 21 checks. If one fails it is said, and nothing can be saved.
- **Steep overhangs aren't checked.** Look at the sliced preview before printing.
- The core is as narrow as lets every piece out. **Core width** under **Advanced** chooses another.
- A part bigger than your printer is named. The size starts as what one nozzle of an H2D reaches, 325 x 320 x 320 mm.
- Shrinkage, gaps and the printer's size are remembered. The shape isn't.
