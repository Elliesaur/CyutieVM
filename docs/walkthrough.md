# Protecting Calc one layer at a time

This page protects one small method over and over and adds a layer on each build. It shows what a decompiler makes of
each one. Every number and excerpt comes from a real build.

The method is `(a + b) * a`, six IL instructions. In the last build it is one of 96,024 methods in a 148.1 MB assembly
with 51.4 million IL instructions. The engine that runs it is itself a program of a second engine. The records it reads
rewrite themselves every time they run. Eight anti-debug readers are compiled into the program. It still prints 21.

How the builds were made:

- The input is a console program whose `Calc` method is six IL instructions. `Main` calls `Calc(3, 4)` and prints
  21. `Calc` is marked `NoInlining`. The compiler otherwise inlines it into `Main` and works out the 21 while it builds.
- Every build uses `--nonce 00112233445566778899aabbccddeeff`. The seed makes the same choices each time and only the
  layer being added changes.
- Every protected build prints 21 like the original.
- Every build names the forms it uses. The Program form is `program-bodies` until step 7 to keep the routine with `Calc`
  comparable. The Masking form is `xor-rotate-per-site` until step 10.
- All builds come from one version of the compiler. Another version draws other numbers. The sizes then differ by about
  one percent and the shapes stay the same.
- `loops` and `paths` are left out of the steps. `Calc` has no loop and is too short to copy.
- The names are the ones a build ships with: two letters and twelve hexadecimal digits picked by the seed. The same
  routine can have a different name in two excerpts. Comments in the excerpts say what each part does.
- C# excerpts are dnSpyEx's decompilation of the protected assembly, trimmed where marked. Run times are the median of
  nine runs on one machine. Step 12 is the median of three.

## The method

```csharp
[MethodImpl(MethodImplOptions.NoInlining)]
static long Calc(long a, long b) => (a + b) * a;
```

```
IL_0000: ldarg.0
IL_0001: ldarg.1
IL_0002: add
IL_0003: ldarg.0
IL_0004: mul
IL_0005: ret
```

## Size and run time by step

| Step | What is added | Assembly size | Methods | Where `Calc` is | Run time |
|---|---|---|---|---|---|
| 0 | Nothing: the original | 4,608 bytes | 2 | 6 bytes of IL | 47 ms |
| 1 | The generated engine with `erasure` only | 367,104 bytes | 110 | a routine of 2,794 bytes of IL | |
| 2 | IR hardening | 367,104 bytes | 110 | 2,794 bytes | |
| 3 | `branch` | 367,104 bytes | 110 | 2,794 bytes | |
| 4 | `dissolution`, `shaping` | 369,664 bytes | 110 | 2,794 bytes | |
| 5 | `diversification` | 377,344 bytes | 110 | 3,430 bytes | |
| 6 | `naming`, `shuffling`, `integrity`: the default build | 577,536 bytes | 407 | 4,815 bytes | 196 ms |
| 7 | Programs stored as records | 525,824 bytes | 289 | records with 5 handlers | 139 ms |
| 8 | Three handlers per kind | 568,832 bytes | 335 | records with 15 handlers | 137 ms |
| 9 | Metamorphic records | 591,360 bytes | 325 | a multiply handler grows from 233 to 340 lines | 152 ms |
| 10 | Four variant slots | 626,176 bytes | 338 | records with 15 handlers | 145 ms |
| 11 | One level of depth | 9,020,928 bytes | 6,211 | a program of an engine that is itself a program | 761 ms |
| 12 | Anti-debug readers | 148,069,376 bytes | 96,024 | as in step 11 | 35,968 ms |

## Step 1: the engine

After the first build, `Program`, `Calc` and `Main` are gone as written. The entry point is all that is left of `Main`.
An exception handler that only rethrows is left out here:

```csharp
internal static void bl3a3fda3090eb()
{
    klc634ddcf4f4b.cx1b7df8abe9c6 = CultureInfo.CurrentCulture;
    su4060f84fb5ff.bn4073a3217aee = CultureInfo.CurrentUICulture;
    Thread thread = new Thread(hv01e6e355a8e6.kh827513b14d44, 33554432);
    thread.Start();
    kl5ddfc777370e.sn1dc6d413fd42();
    thread.Join();
}
```

It keeps the caller's culture, starts the engine on a thread with a 32 MB stack and waits for it. The call in between
starts up to four background threads that compile the engine while the program starts. `--no-compile-ahead` leaves it
out. The assembly has 109 methods in 84 types. None of them is `Calc`.

`Calc` is the routine `id4dc1c6770e4c`. This is part of it with comments added:

```csharp
internal unsafe static ulong rq754485fab6bb(ulong A_0, vre1695e0fc63c A_1)
{
    // Stop unless entered at this routine's own position.
    ulong num = cn5bfbec0edd71.fk5d04612f1156(705UL, A_1);
    ulong num2 = ix0cc113098d07.qz5883a0dff3ff[3] ^ 12700150949196350145UL;   // a key word
    ...                                                                        // unmask, mix with A_0
    if (num3 + num != 1272393238913194947UL)
    {
        throw ameb67314a5cea.krd334f7260ac1(null, 5163564253353833729L, 0L);
    }

    // Take a and b. Each comes as two words: a masked value and its mask.
    num = hra2991bc7fbf6.qtb26617537886(1UL, 0UL, A_1);
    num2 = nx06faa40d661c.pt188a4a4282e3;
    num3 = hra2991bc7fbf6.qtb26617537886(1UL, 1UL, A_1);
    num4 = hbba46641f7d7a.lz4dfa60dd2799;

    // Write 0 to 3 words from temporary 7 on. The count comes from a stack address and varies per run.
    ...

    // a + b on the two words of each. The carries are worked out in routines of their own.
    ...                                                                        // about forty lines
    num += num3;
    num2 += num4;
    ...                                                                        // carries, rotate, store, read back

    // (a + b) * a the same way.
    num7 = num * num3 + num6;
    num9 = num3 * 15296417063198632561UL;
    num7 -= num9;
    ...

    // Return the result through the Activation form, leave and return the next position.
    gj408aa0e535bc.mv84afe53970a9(num ^ num3 ^ num2, 1UL, A_1);
    iy7c0c415b79bf.fb819bd845c5ff(A_1);
    return 2451449130UL;
}
```

Six instructions became 2,794 bytes of IL. The `+` and `*` are still there. They work on the words that `a` and `b` are
split into under keys derived from the seed. The routine refuses to run unless it is entered at its own position.

## Steps 2 to 6: the protection plan

The rest of the default plan adds 210 KB to the assembly. `Calc`'s routine grows from 2,794 to 4,815 bytes.

- IR hardening and `branch` leave the assembly byte for byte as step 1 left it. On the generated engine, IR hardening
  rewrites comparisons against constants and arithmetic on narrow values. This program has neither. `branch` adds opaque
  branches where the program branches. `Calc` and `Main` run straight through.
- `dissolution` and `shaping` inline the engine's small routines into their callers and pick new signatures. That
  adds 2.5 KB and leaves `Calc`'s routine the same size.
- `diversification` rewrites the engine's own bodies including `Calc`'s routine. Most of what it adds there depends on
  keys. A key read costs a call every time a routine runs. A routine that a loop reaches gets one only if it is large. A
  loop here is a cycle in a routine's control flow. A routine that runs once each time the host enters the engine does
  not count. Neither does a call placed after a loop's exit.

  `Calc`'s routine grows to 3,430 bytes and starts with reads of key values the engine wrote at start up. Step 1 mixes
  a word like this:

```csharp
num3 = A_0 * num3;
num4 = num3 >> 25;
num3 ^= num4;
```

  Step 5 has this in its place. `num2`, `num4` and `num5` come from key values:

```csharp
num8 = (((A_0 * num8) ^ (ulong)num5) + (ulong)num5) * (ulong)num2;
num9 = ((num8 * (ulong)num4 - (ulong)num5) ^ (ulong)num5) >> 25;
num8 = (num8 * (ulong)num4 - (ulong)num5) ^ (ulong)num5 ^ num9;
```

  The word is multiplied by an odd key value and then by that value's inverse. Another key value is mixed in and taken
  out again. The routine works the inverse out from the key read with Newton's method.

  A sum can become a keyed nonlinear expression. Step 1 checks its position with
  `num3 + num != 1272393238913194947UL`. Step 5 has this. The long product is zero only under the right keys:

```csharp
if (-(~(num12 ^ num11)) - (num12 & num11) * ((num12 & num11) | ~num12)
        * ((num ^ num5 ^ 6445493045436376574L) * 3944365343103445327L)
        + -1L + ((num12 & num11) << 1) != 1272393238913194947L)
```

- `naming` strips exception messages and attributes. `shuffling` reorders members. `integrity` ties the program's
  constants to the running assembly. Together they add 200 KB and take the assembly from 110 methods to 407. Most of the
  new methods are small hashes and copies that belong to the readings `integrity` makes.

With `integrity`, routines all over the engine each read a different part of the running image: its data, code and
metadata. The engine masks values with what those readings return. The build report counts 164 readings for this
program. `Calc`'s routine grows to 4,815 bytes. Much of the new code is readings of its own. Here is the start of one
with comments added:

```csharp
// An address that differs in every run. What is read below is kept under it.
num8 = -1233327520684658826L;
num9 = (long)((ulong)typeof(Attribute).TypeHandle.Value);
...
num4 = ald39b6fee18d3.lh416d9ae48026;         // what an earlier entry read
if (num4 == 0L)
{
    ...                                       // ask the runtime for the metadata of this assembly through calli
    do
    {
        intPtr = (IntPtr)num;                 // read eight bytes of it
        num4 = new Func<IntPtr, long>(Marshal.ReadInt64).Invoke(intPtr) + num4;
        num4 = ((num4 << 28) | (long)((ulong)num4 >> 36)) * 8260718418330412923L;     // and hash them
        num += 8L;
    }
    while (num < num6);
    ...
}
```

Step 1 has the line `num6 = num5 * 6412388101119938947UL`. Here the number is a literal under what another reading gave:

```csharp
num24 = num23 * (ulong)(1519404386766696404L + num6);
```

No branch compares a reading with anything. A change to what is read gives different numbers and the values masked with
them come out wrong. Five copies of this build had one bit changed in a method name, a type name, a field name, the
watermark or a constant of the engine. All five stopped with an exception. A copy with the time stamp in the file header
changed still printed 21.

## Step 7: records

`--instruction-set chosen` stores the programs as records that handlers execute. `Calc`'s operations become records.
There is an add, a multiply and a return among them. The engine runs them the way an emulator runs instructions. A
record's head is read from the program's table, unmasked and mixed under a key. A tree of comparisons on the result
picks one of five handlers. There is one for each kind of operation the two methods use. Part of the tree:

```csharp
if (num5 < 3634270370447342623UL)
{
    if (num5 == (ulong)(1314446234614545196L + num3))
    {
        return jf4a1e3f119771.vre1695e0fc63c(A_0, A_1, A_2, A_3);
    }
    if (num5 == 3523951931409552704UL)
    {
        return msa9bceae3003c.ry37fda27c061b(A_0, A_1, A_2, A_3);
    }
    ...
}
...                                                                        // two more branches of the tree
throw an5bc915c7ac26.cs2c6f44dd743c(null, 5961278518640779650L + num3, 0L);
```

The multiply handler reads its record's seven fields in an order of its own (1, 6, 5, 2, 7, 4, 3) and unmasks each with
a table entry for its position, constants and a multiple of the record's key. It multiplies the two operands and writes
the product where the record says. Each operand is two words. The handler is 233 lines of C#.

## Step 8: three handlers per kind

`level-bodies = 3` gives every kind three handlers. Each reads the record's fields in its own order. Each record names
one of them. There are now 15 handlers behind a deeper tree of comparisons. The seed decides which of the three each of
`Calc`'s records uses.

## Step 9: metamorphic records

`metamorphic = true` makes every record carry a turn. Each time a handler runs, it writes its whole record back under
the next turn. The bytes of a record change every time it executes. A multiply handler grows from 233 to 340 lines. It
rewrites each field. Some of the masks are combined by a keyed nonlinear expression. This is part of it:

```csharp
// The next turn from the current one.
num37 = num14 + 3884658259156287763UL;
// Field 1 of the record rewritten under the new turn. num38 is the xor of its masks under the two turns.
num40 = num14 * 10926364013297127799UL;
num38 = num37 * 10926364013297127799UL;
num38 = num40 ^ num38;
...
num22 = num22 ^ num23 ^ 16553939989555442348UL ^ num38;
...
fh8c06ac695152.bk2de4b90ed529(3UL, num39, num22, A_3);
// Field 3. The two masks are combined by a keyed expression.
num23 = (ulong)(-(ulong)((num2 ^ num ^ -8588330193466099005L) * 8419161102933049695L
        * ((num8 & num7) * (~(ulong)(num8 ^ num7) ^ ~(ulong)(num8 | num7))))
        - ~(ulong)(num8 | num7) + ~(ulong)(num8 & num7));
...   // and the same for the other fields
```

## Step 10: four variant slots

`variant = 4` splits the program into four variants. Each is decoded with its own values. The assembly now has 338
methods and is 626 KB for a method that was 6 bytes of IL. It still has 15 handlers. The dispatch masks what one of them
returns and chooses between two ways as it runs.

## Step 11: depth

`depth = 1` adds a second level. The engine that runs `Calc` is itself a program of a second engine. 132 of the inner
build's 139 methods become 4.7 MB of bytecode run by the outer engine. The assembly is 9.0 MB with 6,211 methods in 465
types and 3.2 million IL instructions. The program takes 0.8 seconds to print 21. The protect takes 44 seconds and 1.6
GB of memory.

## Step 12: anti-debug

The last build keeps everything from step 11 and adds `[anti-debug] level = "normal"`. Every anti-debug reader is
injected: hooks, tracer, profiler, integrity, debugger, executor, layout and cpu.

The readers are injected before anything is compiled. They become part of the program and run inside the engine like
`Calc` does. Their results are mixed into values the program uses. There is no branch and no obvious check to patch. A
debugger or profiler gets wrong values. The engine also looks at its process itself in 175 places. The build report says
it looks for changed code in 89,418 of its 89,636 routines.

The inner level has 75.7 MB of bytecode from 957 of 965 methods. An outer engine of 571 types runs it. The assembly is
148.1 MB with 96,024 methods in 1,470 types and 51.4 million IL instructions. It takes 36 seconds to print 21. The
original takes 47 milliseconds. The protect took 16 minutes and 22 GB of memory on a machine doing other work. A build
with anti-debug has the JIT optimise every method of the engine fully before its first call. That is part of the run
time.

## What ships

Step 12 is the heaviest build here and is too slow for most code. Step 10 runs in 145 ms and the default build in 196
ms. It is the heaviest build here that costs little. This is one of its multiply handlers in dnSpyEx:

```csharp
internal unsafe static ulong lh39115cfde1d8(ulong A_0, ulong A_1, ulong A_2, mtfa055a164f81 A_3)
{
    ulong num10;
    try
    {
        long num = (long)ge7a8dc11f9b45.fhfba8c47eb999(700UL, A_3);
        long num2 = (long)ge7a8dc11f9b45.fhfba8c47eb999(701UL, A_3);
        long num3 = num | 1L;
        long num4 = num3;
        num4 *= 2L - num3 * num4;
        ...   // about 380 more lines
        sx66789d5e07f2.ed42b61898fee2(num26, num33, num10, A_3);
        fh8c06ac695152.yjbd1dad2cedd9(num37, A_3);
        num10 = A_1;
    }
    catch
    {
        throw;
    }
    return num10;
}
```

Nothing in it says that it is a multiply handler. There are 15 routines like it. A comparison tree picks between them
using a value that depends on the recovered seed. The record it reads is rewritten every time it runs.

## Adding a constant

Change the method to `(a + b) * a + 60` and follow the 60.

In steps 1 and 2 it is a literal in `Calc`'s routine:

```csharp
num = (((num ^ num4) - num4) ^ num5) + 60UL;
```

The value it is added to is still split into words. The line does not show what that value is.

Once `diversification` is in the plan, its `engine constants` stage hides the 60. At step 5:

```csharp
num7 = (ulong)(((~(num12 & num11) - ~(num12 | num11) + (num ^ num5 ^ -9108744350877716634L)
        * ((num12 | num11) * ~num11) - (long)num9) ^ (long)num13) + (-3034017248672662869L ^ num3));
```

`num3` is a key value the engine writes when it starts. It comes from keys derived from the seed. The 60 exists only at
run time as the exclusive or of that key value and the literal.

In the default build of step 6, `integrity` also masks the program's literals with readings of the assembly. `Calc`'s
routine is then 26,667 bytes of IL. Without the constant it was 4,815. The 60 is assembled from a literal and about
a hundred words read earlier in the routine:

```csharp
num60 = (((num60 ^ num132) - num132) ^ num133) + (ulong)((( ... (((1228606600799756057L ^ num8) + num40 + num124)
        ^ num121) + num123 + num122) ^ num120) + num119) ... ^ num11) + num10) ^ num9);          // + 60
```

A patched assembly reads differently and gets a different number. The stage tries every number of the program before any
of the engine's own. A number of the program gets a key read even in a routine a loop reaches.

With `packed-bytes`, the decompiled assembly has no literal 60 either.

With programs stored as records, no handler has a 60 in it either. The build has six handlers where the plain `Calc` had
five. Adding a constant is another kind of operation than adding two values. The 60 is a masked field of the record that
handler reads. Reading the handler shows that a constant is added but not which one.

## The same method under other forms

The steps above keep the forms fixed. These builds start from step 6 and change one form each. The nonce is the same.

### `fragmented-blocks`: one method as a chain of routines

`Calc` becomes a chain of routines. The entry checks its position and calls the first fragment with two values the seed
picked. The first fragment does nothing unless it receives exactly those values. It takes `a` and `b`, adds them, stores
the sum and calls the next fragment. That one multiplies and returns:

```csharp
// The entry after its position check. Both values are made with key values.
num5 = dc3133d4ee98c3.op1d92c137ae7d(..., ..., A_1);

// The first fragment.
if (A_0 == (ulong)(4180524156369794782L + num9) && A_1 == 16008471607262041526UL)
{
    ...                                                                    // take a and b and add them
    km9ebee762794e.oe4e4467c3c7d2(0UL, 6UL, num20, A_2);                   // store the sum at location 6
    num20 = ... cdb2bc49a93382.ybe633b81a2ff6(-1783595489892205932L, A_2) ...;     // call the next fragment
}
else
{
    num20 = 429268177UL;
}
```

`block-closures` and `forward-threaded-blocks` differ in how they group blocks and reach the next one. `Calc` has a
single block. Under both of them its work is in one routine much like the step 6 routine. They change more in a method
with branches and loops.

### `operand-stack-and-cells`: temporaries on a stack

With the `register-file-and-cells` of the steps above, the sum goes to location 6 of a register file. Under
`operand-stack-and-cells`, temporaries are on an operand stack in the engine's cells. The sum is pushed and popped
straight back before the multiply. The stack pointer is in the activation's state.

### Three of the Masking forms

The sum `a + b` is masked before it is stored and unmasked when it is read back. These three Masking forms do that with
different relations. [The table of forms](generated-engine.md#the-forms) has the others. Every constant comes from the
key words the engine derives from its seed. `share` is the word the value was already masked with:

```csharp
// xor-rotate-per-site storing: xor, rotate by a key-derived amount, add
k = keyWords[12] ^ 0x180000000018006L;  r = ((k >> 27) & 63) | 1;
x = num ^ k ^ 0xE5BB68B6C695F2AC ^ share;  num = ((x << r) | (x >> (64 - r))) + (k | 1);

// affine-per-site storing: xor and multiply by a key word mixed with the site's own number (location 6)
k = keyWords[20] ^ (6L * keyWords[21]);
num = ((num ^ (k | 1) ^ 0x2779035672150805 ^ share) * keyWords[22] + k) ^ k;

// xor-add-per-site reading back: subtract a value made from the key's square and xor
k = keyWords[12] ^ 0x30018000006L;
num = (num - (((k * k) ^ (k >> 47)) | 1)) ^ 0x3B825EDC06FC4ADB;
```

Each line is condensed from the decompiled routines. The key words have readable names here. In the affine form the
site's location number takes part in the mask. The same value stored at two locations looks different.
