# Heat and gauges

**Code:** `Src/Modelr.Agent/Health/HealthMonitor.cs`, `Src/Modelr.Agent/Mac/MacReadings.cs` (reading), `Src/Modelr.Core/Health/Gauge.cs` (words and
colors, for the app and `modelr health`).

## The heat rule

macOS gives a level: `notifyutil -g com.apple.system.thermalpressurelevel`. 0 is normal. At the limit, 2 unless changed, the running job is
stopped and the queue pauses, saying why. It stays paused until you resume it: **Resume** in the app, or `modelr resume`.

With several [side by side](jobs.md#side-by-side), one is stopped at a time: the short one, then the newest. The next goes only if the Mac is still
as hot a minute later, or gets hotter before that. The queue is paused from the first.

Every change is logged, and each job keeps the highest level while it ran. A module can read the level (`run.Heat`) and do less before the limit
is reached, as [Playtest](../modules/playtest.md) does.

Heat is read before the gauges and on its own, so a gauge that fails can't get in its way.

## The gauges

Heat, processor, graphics, memory, swap and disk, and which job ran. Read every 2 seconds while someone looks (asked in the last 15), otherwise
every 5. The last 10 minutes are kept, in memory only.

- **One that can't be read says "can't be read".** It never shows as 0.
- Temperatures, fan speed and power aren't there: macOS gives them only to an administrator.
