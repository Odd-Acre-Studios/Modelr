# Making a game's playtests fast

For whoever builds a game that [Game playtest](playtest.md) runs. The numbers are from a real one: a Unity action game with up to 170 creatures,
in a dedicated server build with Mono, on a Mac with 10 processors. Other engines differ in the details, not in the order of the steps.

**What to expect:** 600 fights went from about 430 seconds to 222, and every one still went exactly the same way. Without the start of the program, a
fight went from 9 to 25 times faster than real time.

## The short version

1. **Measure first.** Time the parts of a frame and the start of the program. `-nographics` only means nothing reaches a screen; the game may
   still do nearly all the work for one.
2. **Play many of the game's frames in each frame of the engine.** This saved the most.
3. **Skip what only looks or sounds good:** particles, damage numbers, trails, blood, interface, sound.
4. **Prove that nothing changed** by comparing fingerprints, run by run, with the old build.
5. **Don't shorten the fight itself**, such as with fewer steps a second. That is a different game, and its results say nothing about yours.

More at the same time is not a way out: a batch already uses all but two processors. Two playtests side by side took as long as one after the other.

## Where the time went

One frame, in milliseconds, before anything was changed:

| Part | Time | Needed? |
|---|---|---|
| Rules: creatures, hero, bot, items | 0.5 | Yes |
| Effects, blood and interface that nobody sees | 0.5 | No |
| The engine, outside the game's own code | 0.7 | Hardly |

Half of the engine's part was one step, `TimeUpdate.WaitForLastPresentationAndUpdateTime`: Unity waiting for a picture that is never shown.
Starting the program took another 1.3 seconds for each run. After these changes that is about half of the time, and the next thing to look at.

**How to measure it:** put a `Stopwatch` around each part of the update, and add the averages to `numbers` in `result.json`. They come back with the
results, from the Mac itself. Unity's own steps can be timed by putting an extra step after each one with `PlayerLoop.SetPlayerLoop`. A
`ProfilerMarker` doesn't help: it measures nothing in a release build.

## Many frames in one

Let the game's frame be a method that is told how much time has passed, and call it again and again:

```csharp
void Update()
{
    Frame(Time.deltaTime);
    while (Another != null && Another())     // set by the playtest: up to 30 times
    {
        Frame(FrameSeconds * Time.timeScale);
    }
}
```

It only works if nothing in the rules leans on the engine's own frames:

- **Clocks.** `Time.time`, `Time.deltaTime` and `Time.frameCount` stand still in the extra frames. Give the game a clock of its own that counts
  them, and use it everywhere. One forgotten clock is enough: here it was the one behind camera shake. The controls follow the camera, so every
  shake steered the hero a little differently, and only 114 of 600 fights came out the same.
- **Coroutines, `Destroy`, physics and animation events** wait for the engine's next frame. Keep them out of the rules, or play single frames
  while they matter. This game does that while a screen fades.
- **How many at once:** 30 frames leave a thirtieth of the engine's time. More saves next to nothing.
- **Progress** still has to be printed, or Modelr takes the run for frozen after 3 minutes.

## What else was tried

Each alone, on the same 40 fights, out of 1.77 ms for a frame:

| Switched off | Saved | |
|---|---|---|
| Effects: particles, shapes, numbers, blood | 0.60 ms | Skip them where they are made, not only where they are drawn |
| Interface | 0.22 ms | Don't update it. Hiding it as well saved nothing more |
| All but one of Unity's job workers | 0.11 ms | Not needed with many frames in one |
| Animation | 0.08 ms | The same |
| Sound | 0.07 ms | Return early where a sound is played |
| Cameras, lights | Nothing | `-nographics` takes care of them |
| Memory clean-up | Next to nothing | Leave it on |

## Proving that nothing changed

The `fingerprint` is for this. Mix positions, health and the number of creatures into it about once a second of the game, not only the end result:
two fights can both be won and still have gone differently.

1. Play the same seeds with the old build and the new one, on the same Mac. Another kind of processor may round differently.
2. Compare the fingerprints in `results.json` seed by seed. All have to be the same, not most.
3. Do it for very different scenarios: early and late, one player and several, losing and trying again. A few runs of each are enough.
4. If some differ, look for a clock or a random number that something unseen was using too. Effects need their own random numbers from the start, or
   skipping them changes the fight.

## Still possible

- **Several runs in one program** would save most starts, now half of the time. Modelr starts the game once for each run today, so both sides would have to change, and
  the game would have to forget everything between two runs.
- **IL2CPP** instead of Mono makes Unity's C# faster. Not tried here: Unity has to make that build on a Mac.
