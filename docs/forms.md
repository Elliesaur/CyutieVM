# How fast and how safe each form is

The engine has a few jobs to do, like keeping values or calling a method. It knows several ways to do each job. We call
them forms. Your build picks one form for each job. The [generated engine](generated-engine.md#the-forms) page says how
they work.

This page shows how much time each form takes and how much it hides. Most of them take about the same time. Forms that
hide a lot more can take longer.

## The jobs

- **Store**: where values are kept.
- **Masking**: how kept values are hidden. Every place in memory uses another secret number.
- **Program**: how your code is written down.
- **Control**: how the engine finds the next step.
- **Calls**: what happens when one method calls another.
- **Memory layout**: how memory is divided. It has four parts: short-lived values, calls, objects and fixed values.
- **Errors**: how `throw` and `catch` work.
- **Types**: how the engine knows what an object is.
- **.NET calls**: how your program calls .NET.
- **Waiting**: how `await` works.
- **Threads**: how threads are kept apart.
- **Seed**: how the secret number behind every key is found.
- **Locked code**: how code behind a password is opened.

## The test programs

We run three programs without protection and then with it. The times are from start to finish.

| Program | What it is | Without | With |
|---|---|---|---|
| Minimal | Adds seven numbers and prints one line. Nearly all of its time is starting up. | 47 ms | 192 ms |
| Medium | A small shop with a few products and five orders. It has classes, a list, one error and one `await`. A lot of small tools look like this. | 61 ms | 406 ms |
| Complex | Does real work: a game of life, sorting, a checksum, a cache, errors, `await` and four threads. | 67 ms | 928 ms |

## How to read the numbers

**Slower** compares a protected program with the same program without protection. 100% slower means it takes twice as
long. Only one job changes at a time. The other jobs always use the first form of their group.

Each number is the middle of five builds. Two forms with the same number are equally fast as far as we can measure.

A dash means the program does not use that job.

A **short-lived value** is one that is only needed for a moment. In `a * b + c` that is the result of `a * b`.

Code that only calculates in a tight loop slows down much more than these programs. Keep such code out of the protection
if it has to be fast.

**Security** is our own opinion and not a measurement. A program without protection gets 0. We gave 9 to the best forms we
had when we started this page. Newer forms can get 10 or more. We look at three things:

- If you stop the program and look, how little can you read?
- If you run it twice, how different does it look?
- How different is it from a normal virtual machine?

We also attacked a small test program with a debugger, a tracer and a copy of its memory. A form lost points when an
attack that worked on an older form worked on it just as well. No form hides a call from someone who watches .NET
itself.

One weak form does not make a build weak. All jobs work together and a build is never only one form.

## The forms

| Form | Job | What it does | Minimal | Medium | Complex | Security |
|---|---|---|---|---|---|---|
| `register-file-and-cells` | Store | Keeps most short-lived values in one row of slots and the rest in memory | 310% slower | 560% slower | 1,300% slower | 4/10 |
| `operand-stack-and-cells` | Store | Keeps most short-lived values in a pile, like plates, and the rest in memory | 310% slower | 560% slower | 1,300% slower | 5/10 |
| `host-locals-and-cells` | Store | Gives every short-lived value a variable of its own | 310% slower | 560% slower | 1,300% slower | 5/10 |
| `locals-by-halves-and-cells` | Store | Gives the first 24 to 48 short-lived values a variable of their own and keeps the rest in memory | 310% slower | 560% slower | 1,300% slower | 5/10 |
| `reshuffled-cells` | Store | Keeps short-lived values in a deck of cards that is shuffled all the time. A value never stays in one place | 310% slower | 560% slower | 1,300% slower | 12/10 |
| `xor-rotate-per-site` | Masking | Mixes the value with a secret number and then moves its bits around in a circle | 310% slower | 560% slower | 1,300% slower | 6/10 |
| `affine-per-site` | Masking | Multiplies the value and mixes it with a secret number | 310% slower | 560% slower | 1,300% slower | 6/10 |
| `xor-add-per-site` | Masking | Mixes the value with two secret numbers | 310% slower | 560% slower | 1,300% slower | 6/10 |
| `chain-per-site` | Masking | Changes the value in three to five random steps, like multiplying it or moving its bits | 310% slower | 560% slower | 1,300% slower | 8/10 |
| `halves-over-halves` | Masking | Cuts the value in two and uses each half to hide the other | 310% slower | 600% slower | 1,400% slower | 10/10 |
| `new-coat-every-time` | Masking | Hides a short-lived value in a new way each time it is used | 310% slower | 560% slower | 1,300% slower | 10/10 |
| `fresh-paint` | Masking | Hides everything in memory in a new way each time the program starts. Two runs have almost nothing in common | 310% slower | 560% slower | 1,300% slower | 12/10 |
| `fragmented-blocks` | Program | Cuts each piece of your code into smaller pieces that run one after the other | 310% slower | 560% slower | 1,300% slower | 8/10 |
| `block-closures` | Program | Spreads the pieces of your code over several methods | 380% slower | 560% slower | 1,300% slower | 6/10 |
| `program-bodies` | Program | Keeps neighboring pieces of your code in one method and goes back to its start after each piece | 390% slower | 560% slower | 1,300% slower | 5/10 |
| `forward-threaded-blocks` | Program | Lets a piece of your code go straight to a later one without going back to the start | 360% slower | 560% slower | 1,300% slower | 6/10 |
| `packed-bytes` | Program | Keeps a small record for each step and checks it. Only used when you ask for it | 380% slower | 560% slower | 2,100% slower | 4/10 |
| `phone-book` | Program | Calls every piece of your code by an address from a phone book. The book is written anew each time the program starts | 310% slower | 560% slower | 1,200% slower | 9/10 |
| `two-faced-code` | Program | Lays two unrelated pieces of your code on top of each other. Only the engine knows which of the two it is running | 430% slower | 840% slower | 1,950% slower | 10/10 |
| `next-in-host-local-by-computed-offset` | Control | Calculates the next step from the current one | 310% slower | 560% slower | 1,300% slower | 5/10 |
| `next-in-store-by-target-table` | Control | Looks up the next step in a table | 310% slower | 560% slower | 1,300% slower | 4/10 |
| `next-in-store-by-turned-word` | Control | Scrambles the number of the next step. Only the current step can unscramble it | 310% slower | 560% slower | 1,300% slower | 6/10 |
| `rolling-code` | Control | Keeps the next step under a code that is used once, like a car key | 310% slower | 560% slower | 1,300% slower | 9/10 |
| `three-clocks` | Control | Spreads the next step over three clocks. Only all three together say where it goes | 310% slower | 560% slower | 1,300% slower | 9/10 |
| `explicit-frame-band` | Calls | Puts each call right behind the one that made it | 310% slower | 560% slower | 1,300% slower | 4/10 |
| `linked-records` | Calls | Puts each call in a free spot in memory with a link to the one that made it | 310% slower | 560% slower | 1,300% slower | 5/10 |
| `answer-apart-records` | Calls | Like `linked-records`, but the result of a call is kept in another place | 310% slower | 520% slower | 1,300% slower | 6/10 |
| `answer-on-a-stack` | Calls | Like `linked-records`, but the results of calls are kept in a pile of their own | 310% slower | 560% slower | 1,300% slower | 5/10 |
| `torn-records` | Calls | Shuffles the variables of a method each time it is called. Two calls keep nothing in the same place | 310% slower | 560% slower | 1,300% slower | 10/10 |
| `hidden-way-back` | Calls | Calls jump from room to room by a secret formula. The way back is written down nowhere. It is the formula backwards | 310% slower | 560% slower | 1,300% slower | 12/10 |
| `four-bands` | Memory layout | Cuts one block of memory into four parts, one behind the other | 310% slower | 560% slower | 1,300% slower | 3/10 |
| `separate-extents` | Memory layout | Gives each of the four parts its own range of addresses | 310% slower | 560% slower | 1,300% slower | 4/10 |
| `interpolated-bands` | Memory layout | Cuts one block of memory into four parts. A formula says where each part starts | 310% slower | 560% slower | 1,300% slower | 5/10 |
| `moving-day` | Memory layout | Puts everything in memory in another place each time the program starts | 310% slower | 560% slower | 1,300% slower | 12/10 |
| `confetti` | Memory layout | Throws the values in memory around like confetti. Two neighbors in your program are never neighbors in memory | 310% slower | 610% slower | 1,500% slower | 12/10 |
| `sentinel-answer` | Errors | A call that fails returns a special number and the caller checks for it | 310% slower | 560% slower | 1,300% slower | 4/10 |
| `carrier-and-clause-table` | Errors | Looks up in a table where to go when something fails | 310% slower | 560% slower | 1,300% slower | 4/10 |
| `sentinel-over-chain-bits` | Errors | A call that fails returns a special number that also says what kind of error it is | 310% slower | 560% slower | 1,300% slower | 5/10 |
| `two-lamps` | Errors | Two lamps in random colors show if something failed. The same color means all is well | 310% slower | 560% slower | 1,300% slower | 9/10 |
| `secret-handshake` | Errors | Gives an error a new number each time it happens. A `catch` recognizes it by a hidden multiplication | 310% slower | 600% slower | 1,300% slower | 10/10 |
| `tagged-word` | Types | Puts a tag on a value that stands for an object | 310% slower | 560% slower | 1,300% slower | 4/10 |
| `own-extent` | Types | Keeps everything that stands for an object in its own part of memory | 310% slower | 560% slower | 1,300% slower | 5/10 |
| `multiplied-mark` | Types | Multiplies the number of an object to mark it as one | 310% slower | 560% slower | 1,300% slower | 6/10 |
| `types-as-primes` | Types | Turns every class into one big number. Most questions like "is this a shape?" become a small sum and not a list of classes | 310% slower | 650% slower | 1,300% slower | 9/10 |
| `types-on-a-map` | Types | Gives every class a place on a hidden map. "Is this a shape?" asks if the place is in the right area | 310% slower | 660% slower | 1,300% slower | 9/10 |
| `numbered-host-calls` | .NET calls | Has one method for each .NET call in your program | 310% slower | 560% slower | 1,300% slower | 3/10 |
| `one-entry-with-selector` | .NET calls | Has one method for all .NET calls. A number says which call it is | 310% slower | 560% slower | 1,300% slower | 5/10 |
| `grouped-entries` | .NET calls | Has a few methods that each make several .NET calls. A number says which call it is | 310% slower | 560% slower | 1,300% slower | 4/10 |
| `one-time-letters` | .NET calls | Seals every request to .NET and its answer with a number that is used once. The same call never looks the same twice | 310% slower | 560% slower | 1,300% slower | 8/10 |
| `borrowed-hands` | .NET calls | Asks ordinary .NET helpers to make each call. Every call picks another helper | 310% slower | 560% slower | 1,300% slower | 6/10 |
| `state-in-dynamic-record` | Waiting | Saves a waiting method in a record of its own in memory | - | 560% slower | 1,300% slower | 5/10 |
| `sealed-letter` | Waiting | Seals everything a waiting method leaves behind. Each method that waits gets a new key | - | 560% slower | 1,300% slower | 10/10 |
| `musical-chairs` | Waiting | Gives the values of each waiting method other seats. Only its ticket says who sits where | - | 560% slower | 1,300% slower | 10/10 |
| `stacked-blocks` | Threads | Each thread has its own memory and keeps it for the next time | - | 560% slower | 1,300% slower | 4/10 |
| `fresh-blocks` | Threads | A thread gets new memory each time it starts running protected code | - | 560% slower | 1,300% slower | 5/10 |
| `pooled-blocks` | Threads | Threads borrow memory from a shared supply and give it back | - | 520% slower | 1,300% slower | 5/10 |
| `two-notebooks` | Threads | Writes half of every value in one notebook and half in another. Each time it is written the halves are different | - | 600% slower | 1,350% slower | 9/10 |
| `hot-desking` | Threads | The values of a thread never keep a desk of their own. They all move every few dozen writes | - | 620% slower | 1,400% slower | 10/10 |
| `recovered-from-material` | Seed | Calculates the secret number from hidden data in one go | 310% slower | 560% slower | 1,300% slower | 4/10 |
| `split-recovery` | Seed | Calculates two halves and joins them. One half alone is useless | 310% slower | 560% slower | 1,300% slower | 6/10 |
| `folded-runs` | Seed | Calculates the secret number in several steps. Each step needs the one before it | 310% slower | 560% slower | 1,300% slower | 5/10 |
| `any-three-shares` | Seed | Splits the secret number into five parts that are new each time. Any three of them can work together. They are never put back together | 310% slower | 560% slower | 1,300% slower | 10/10 |
| `treasure-walk` | Seed | Spreads the secret number over a table of 256. Every key is the end of a walk through it | 310% slower | 560% slower | 1,300% slower | 10/10 |

## Code behind a password

These forms are only used by [code that is locked with a password](protections.md#password-guarded-code). We tested them
with the medium program and locked the method that sells something. It takes 63 ms without protection.

Once the code is open the engine clears the password and the key it made from it. `broken-key` also clears the keys of
the single parts. Your program's own copy of the password stays in memory for as long as your program keeps it.

| Form | Job | What it does | Medium, locked | Security |
|---|---|---|---|---|
| `per-region-independent-keys` | Locked code | Gives each locked part a key of its own | 960% slower | 8/10 |
| `block-chained-regions` | Locked code | Makes the key of a part from the parts that ran before it | 960% slower | 9/10 |
| `tree-chained-regions` | Locked code | Makes the key of a part from the key of the part above it | 960% slower | 9/10 |
| `broken-key` | Locked code | Breaks the key off in the lock. Once everything is open there is no key left in memory | 960% slower | 10/10 |
| `room-by-room` | Locked code | Every locked part holds half of the key to the next one. One wrong bit and the rest stays shut | 960% slower | 10/10 |
