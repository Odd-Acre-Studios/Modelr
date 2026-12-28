# The Fight lab page

Put a hero together with a game's own rules, ask a question about it, and have the Mac fight until there is an answer.

**Code:** `Src/Modelr.Client/Lab` (all of the thinking; `LabSession` is the way in), `Src/Modelr.App/ViewModels/Lab` and `Views/Lab`.
**Tests:** `LabTests`, `LabSessionTests`, `LabRunnerTests`, `LabPageTests`, with an invented game: `Tests/Modelr.FakeTool/PaperKnights.cs`.

**Modelr knows nothing about any game.** The build says which gear, bonuses, talents, skills and rules there are, and its own program does the
sums. So a number here is always the game's, and a changed game needs no change here.

## Using it

1. **Choose a build**: the same zip a playtest takes. Its rules program runs on this PC, so only open builds you trust.
2. **Choose the question.**

| Question | Fights with |
|---|---|
| How good is it? | The hero as it is |
| Which gear is best? | Every mix of the pieces you tick, up to 200 setups and levels together |
| What is a bonus worth? | The hero, and the hero with one good roll more of each |
| Step through a number | One bonus or rule from low to high. The others stay |
| Compare heroes | The hero, and the others you tick |

3. **Change the hero.** Start from one of the build's, from a save of the game, or from one you kept. **Goals** swap bonuses until the hero has
   what you ask. In **Talents**, click to learn and right-click to take back. **Game rules** count only for these fights.
4. **Choose the levels**, or type one, and how many fights. More fights are surer: 100 can be off by 10 points, 1000 by 3.
5. **Run on the Mac.** The app can be closed meanwhile. **As many fights again** adds to what is there.

**Copy setup** puts all of it on the clipboard as text, for another day or another person.

## Reading the results

- **Won** counts only wins within the game's clock, if that is ticked. The thin line over a bar is where the real number could be.
- **Better** or **worse** is said only when luck is an unlikely reason. With many setups it takes more, as one of them always looks lucky.
- All setups fight with the same seeds, so they meet the same luck where the game allows it.

## What a build needs

`lab.json` at the top of the zip, next to `playtest.json`. `LabGuide.cs` has every field; `Tests/Shared/PaperKnightsBuild.cs` is a small complete one.

| Field | Holds |
|---|---|
| `contract` | 1 |
| `game`, `version` | Shown as the build's name |
| `program` | The rules program in the zip, for this PC. The folder it is in is unpacked with it |
| `clockMinutes` | A win after this is too late, or 0 |
| `won`, `late`, `minutes` | The outcome of a won fight, the outcome of one that ran out of time, and the name of the number with its length in minutes |
| `slots`, `items`, `rarities`, `bonuses`, `powers` | Gear, and what each piece can have |
| `talents`, `skills` | With the place of each talent in the tree |
| `fight` | Words for the scenario. The first is the level |
| `rules` | Words for the scenario that change the game's rules |
| `heroes` | To start from. The first is the usual one |

The **rules program** reads a question as one line of JSON, and answers with one line, until its input ends:

| `ask` | Gets | Answers |
|---|---|---|
| `sheet` | `hero`, `play` | `numbers`, `talentPoints`, `skillPoints` |
| `fit` | `hero`, `play`, `goals` | `hero`, `met`, `changed` |
| `rolls` | `type`, `level` | `rolls`: the worst and best of each bonus |
| `import` | `save`, a save file of the game | `hero`, `spares` |

An `error` instead says why not, such as a talent the hero has no points for.

Each setup becomes a playtest whose scenario is one line: `{"play":"height=50 player=2","hero":{...}}`. `play` has the words of `fight` and `rules`,
and `hero` is one as in `heroes`. A scenario can be up to 10,000 characters.
