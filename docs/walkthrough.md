# Protecting Calc one layer at a time

This page protects one small method over and over and adds a layer on each build. It shows what a decompiler makes of
each one. Every number and excerpt comes from a real build.

The method is `(a + b) * a`, six IL instructions. In the last build it is one of 88,292 methods in a 133.3 MB assembly
with 46.6 million IL instructions. The engine that runs it is itself a program of a second engine. The records it reads
rewrite themselves every time they run. Eight anti-debug readers are compiled into the program. It still prints 21.

How the builds were made:

- The input is a console program whose `Calc` method is six IL instructions. `Main` calls `Calc(3, 4)` and prints
  21. `Calc` is marked `NoInlining`. The compiler otherwise inlines it into `Main` and works out the 21 while it builds.
- Every build uses `--nonce 00112233445566778899aabbccddeeff`. The seed makes the same choices each time and only the
  layer being added changes.
- Every protected build prints 21 like the original.
- The Program form is fixed as `program-bodies` until step 7 to keep the routine with `Calc` comparable. The Masking
  form is fixed as `xor-rotate-per-site`.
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
| 1 | The generated engine with `erasure` only | 367,104 bytes | 109 | a routine of 2,794 bytes of IL | |
| 2 | IR hardening | 367,104 bytes | 109 | 2,794 bytes | |
| 3 | `branch` | 367,104 bytes | 109 | 2,794 bytes | |
| 4 | `dissolution`, `shaping` | 369,664 bytes | 109 | 2,794 bytes | |
| 5 | `diversification` | 377,344 bytes | 109 | 3,525 bytes | |
| 6 | `naming`, `shuffling`, `integrity`: the default build | 570,880 bytes | 395 | 4,833 bytes | 142 ms |
| 7 | Programs stored as records | 532,480 bytes | 281 | records with 5 handlers | 166 ms |
| 8 | Three handlers per kind | 567,296 bytes | 322 | records with 15 handlers | 152 ms |
| 9 | Metamorphic records | 590,848 bytes | 325 | a multiply handler grows from 233 to 373 lines | 154 ms |
| 10 | Four variant slots | 623,104 bytes | 334 | records with 15 handlers | 157 ms |
| 11 | One level of depth | 9,262,592 bytes | 6,561 | a program of an engine that is itself a program | 783 ms |
| 12 | Anti-debug readers | 133,284,352 bytes | 88,292 | as in step 11 | 23,310 ms |

## Step 1: the engine

After the first build, `Program`, `Calc` and `Main` are gone as written. The entry point is all that is left of `Main`.
An exception handler that only rethrows is left out here:

```csharp
internal static void bl3a3fda3090eb()
{
    jf4a1e3f119771.cx1b7df8abe9c6 = CultureInfo.CurrentCulture;
    klc634ddcf4f4b.bn4073a3217aee = CultureInfo.CurrentUICulture;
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
internal unsafe static ulong id4dc1c6770e4c(ulong A_0, nk84c0f3387f8a A_1)
{
    // Stop unless entered at this routine's own position.
    ulong num = vh01bfdffa458c.svf3a6b39577b3(705UL, A_1);
    ulong num2 = ix0cc113098d07.oc1fcdcab71466[3] ^ 12700150949196350145UL;   // a key word
    ...                                                                        // unmask, mix with A_0
    if (num3 + num != 1272393238913194947UL)
    {
        throw ameb67314a5cea.krd334f7260ac1(null, 5163564253353833729L, 0L);
    }

    // Take a and b. Each comes as two words: a masked value and its mask.
    num = oaba57e8ff773b.kx74518d7e5732(1UL, 0UL, A_1);
    num2 = dh1147d202b350.tu0e88bf9bb9c7;
    num3 = oaba57e8ff773b.kx74518d7e5732(1UL, 1UL, A_1);
    num4 = kl5ddfc777370e.ld7f778cab9505;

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
    rf6355d4e317d6.kp2e3a85f1be3d(num ^ num3 ^ num2, 1UL, A_1);
    gj408aa0e535bc.mv84afe53970a9(A_1);
    return 2451449130UL;
}
```

Six instructions became 2,794 bytes of IL. The `+` and `*` are still there. They work on the words that `a` and `b` are
split into under keys derived from the seed. The routine refuses to run unless it is entered at its own position.

## Steps 2 to 6: the protection plan

The rest of the default plan adds 204 KB to the assembly. `Calc`'s routine grows from 2,794 to 4,833 bytes.

- IR hardening and `branch` leave the assembly byte for byte as step 1 left it. On the generated engine, IR hardening
  rewrites comparisons against constants and arithmetic on narrow values. This program has neither. `branch` adds opaque
  branches where the program branches. `Calc` and `Main` run straight through.
- `dissolution` and `shaping` inline the engine's small routines into their callers and pick new signatures. That
  adds 2.5 KB and leaves `Calc`'s routine the same size.
- `diversification` rewrites the engine's own bodies including `Calc`'s routine. Most of what it adds there depends on
  keys. A key read costs a call every time a routine runs. A routine that a loop reaches gets one only if it is large. A
  loop here is a cycle in a routine's control flow. A routine that runs once each time the host enters the engine does
  not count. Neither does a call placed after a loop's exit.

  `Calc`'s routine grows to 3,525 bytes and starts with reads of key values the engine wrote at start up. The check of
  the entry position uses the constant `0xC898C2141DD966CC`. Step 1 writes it as it is. The first line below is step 1
  and the rest is step 5:

```csharp
num3 = (num ^ num2 ^ 16553939989555442348UL ^ 14454516395701528268UL) | 1UL;
```

```csharp
num8 = ((((num7 ^ num6 ^ (ulong)(-5635880481007949987L ^ num3) ^ (ulong)(-9120722483175968557L ^ num5)) | 1UL)
        ^ (ulong)num3) + (ulong)num3) * (ulong)num2;
num8 = A_0 * ((num8 * (ulong)num4 - (ulong)num3) ^ (ulong)num3);
```

  The constant is now two literals, each combined with a key value. The result is also multiplied by an odd key value
  and then by that value's inverse. The routine works the inverse out from the key read with Newton's method.

  A sum can become a keyed nonlinear expression. Step 1 works out the address of a word as `num5 + num9`. Step 5 has
  this. Its first term is zero only under the right keys:

```csharp
num14 = (ulong)((num ^ num3 ^ 2127476983558996974L) * 2623719403540409233L
        * (~num16 * (~(num16 & num17) | (num16 | num17))) - (~(num16 & num17) << 1) + (-1L << 1) + (num16 ^ num17));
```

- `naming` strips exception messages and attributes. `shuffling` reorders members. `integrity` ties the program's
  constants to the running assembly. Together they add 194 KB and take the assembly from 109 methods to 395. Most of the
  new methods are small hashes and copies that belong to the readings `integrity` makes.

With `integrity`, routines all over the engine each read a different part of the running image: its data, code and
metadata. The engine masks values with what those readings return. The build report counts 160 readings for this
program. `Calc`'s routine grows to 4,833 bytes. Much of the new code is readings of its own. Here is the start of one
with comments added:

```csharp
// An address that differs in every run. What is read below is kept under it.
num8 = -7188608664029903935L;
num8 = (long)((ulong)RuntimeTypeHandle.ToIntPtr(typeof(Attribute).TypeHandle) + (ulong)num8);
...
num7 = ve0e011c462b88.gy02a957a17fc7;         // what an earlier entry read
if (num7 == 0L)
{
    ...                                       // open an embedded resource through reflection and calli
    do
    {
        calli(System.Void(System.IntPtr,System.Int64[],System.Int32,System.Int32), (IntPtr)num3, array2, 0, 1,
              ldftn(Copy));                   // copy eight bytes of the running image
        num7 = ~(array2[0] ^ num7) * -8041804535191606895L;
        num7 = (num7 << 43) ^ num7;           // and hash them
        num3 += 8L;
    }
    while (num3 < num10);
    ...
}
```

The routine returned the position `2451449130UL` in step 1. Here it is a sum with what the reading gave:

```csharp
num18 = (ulong)(4075785068469256619L + num7);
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
if (num4 < (ulong)(-3254915029038998193L ^ num2))
{
    if (num4 == (ulong)(-4294984248999592634L ^ num2))
    {
        return yo187c5e3e526f.nk84c0f3387f8a(A_0, A_1, A_2, A_3);
    }
    if (num4 == 3523951931409552704UL)
    {
        return fw00513b320ef5.aub650a5397fed(A_0, A_1, A_2, A_3);
    }
}
...                                                                        // two more branches of the tree
if (num4 == (ulong)(-1794624098626305405L + num2))
{
    return cdb2bc49a93382.ybe633b81a2ff6(A_0, A_1, A_2, A_3);              // multiply
}
...
throw bf01441e658738.cs2c6f44dd743c(null, 7303563776932823660L, 0L);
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
the next turn. The bytes of a record change every time it executes. A multiply handler grows from 233 to 373 lines. It
rewrites each field. Some of the masks are combined by a keyed nonlinear expression. This is part of it:

```csharp
// The next turn from the current one.
num37 = num15 + 3884658259156287763UL;
...
// Field 1 of the record rewritten under the new turn. num38 is the xor of its masks under the two turns.
num40 = num15 * 10926364013297127799UL;
num38 = num37 * 10926364013297127799UL;
num38 = num40 ^ num38;
...
num22 = (ulong)((-((num2 ^ num ^ -9024319891900805773L) * (num13 * (num13 & ~num12 & (~num13 & num12))))
        - num12 + (num13 | num12) + (~num13 & num12)) ^ (long)num38);
...
iy7c0c415b79bf.hu3d165314fd9a(3UL, num39, num22, A_3);
...   // and the same for the other fields
```

## Step 10: four variant slots

`variant = 4` splits the program into four variants. Each is decoded with its own values. The assembly now has 334
methods and is 623 KB for a method that was 6 bytes of IL. It still has 15 handlers. The dispatch masks what one of them
returns and chooses between two ways as it runs.

## Step 11: depth

`depth = 1` adds a second level. The engine that runs `Calc` is itself a program of a second engine. 135 of the inner
build's 142 methods become 4.8 MB of bytecode run by the outer engine. The assembly is 9.3 MB with 6,561 methods in 393
types and 3.3 million IL instructions. The program takes 0.8 seconds to print 21. The protect takes 60 seconds and 1.5
GB of memory.

## Step 12: anti-debug

The last build keeps everything from step 11 and adds `[anti-debug] level = "normal"`. Every anti-debug reader is
injected: hooks, tracer, profiler, integrity, debugger, executor, layout and cpu.

The readers are injected before anything is compiled. They become part of the program and run inside the engine like
`Calc` does. Their results are mixed into values the program uses. There is no branch and no obvious check to patch. A
debugger or profiler gets wrong values. The engine also looks at its process itself in 141 places. The build report says
it looks for changed code in 82,030 of its 82,300 routines.

The inner level has 74.9 MB of bytecode from 961 of 970 methods. An outer engine of 513 types runs it. The assembly is
133.3 MB with 88,292 methods in 1,342 types and 46.6 million IL instructions. It takes 23.3 seconds to print 21. The
original takes 47 milliseconds. The protect took 14 minutes on a machine doing other work. A build with anti-debug has
the JIT optimise every method of the engine fully before its first call. That is part of the run time.

## What ships

Step 12 is the heaviest build here and is too slow for most code. Step 10 runs in 157 ms and the default build in 142
ms. It is the heaviest build here that costs little. This is one of its multiply handlers in dnSpyEx:

```csharp
internal static ulong lh39115cfde1d8(ulong A_0, ulong A_1, ulong A_2, zi556bdf2ba411 A_3)
{
    ulong num18;
    try
    {
        long num = (long)wj6ad76dc74cb7.dm463a4698179e(708UL, A_3);
        long num2 = (long)wj6ad76dc74cb7.dm463a4698179e(709UL, A_3);
        long num3 = (long)wj6ad76dc74cb7.dm463a4698179e(703UL, A_3);
        long num4 = (long)wj6ad76dc74cb7.dm463a4698179e(700UL, A_3);
        long num5 = num3 | 1L;
        long num6 = num5;
        num6 *= 2L - num5 * num6;
        ...   // about 350 more lines
        sb354537fa95ae.wh69eb1de62ef1(num34, num37, num18, A_3);
        klc634ddcf4f4b.gt6bcd6ed5f0dc(num41, A_3);
        num18 = A_1;
    }
    catch
    {
        throw;
    }
    return num18;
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
num7 = (((num7 ^ num9) - num9) ^ num13) + (ulong)(-4892983714353242483L + num3);
```

`num3` is a key value the engine writes when it starts. It comes from keys derived from the seed. The 60 exists only at
run time as the sum of that key value and the literal.

In the default build of step 6, `integrity` also masks the program's literals with readings of the assembly. `Calc`'s
routine is then 25,988 bytes of IL. Without the constant it was 4,833. The 60 is assembled from a literal and about
ninety words read earlier in the routine. The add itself has become a keyed nonlinear expression:

```csharp
long num144 = ((( ... (-3110986534875376459L + num6 + num124 + num123) ^ num122) + num119 + num120) ^ ... ) ^ num17;
...
num36 = num144;
num59 = num143 + (ulong)((((-((num36 & num35) * (~num36 & num35) * ((num6 ^ num4 ^ 2127476983558996974L)
        * 2666218595699171507L)) - ~(num36 ^ num35) - ((num36 & ~num35) << 1) + (num36 << 1) + -1L
        + num13 + num12 + num11) ^ num10) + num9) ^ num8);                        // num143 + 60
```

A patched assembly reads differently and gets a different number. The stage tries every number of the program before any
of the engine's own. A number of the program gets a key read even in a routine a loop reaches.

With `packed-bytes`, the decompiled assembly has no literal 60 either.

With programs stored as records, no handler has a 60 in it either. The build has six handlers where the plain `Calc` had
five. Adding a constant is another kind of operation than adding two values. The 60 is a masked field of the record that
handler reads. Reading the handler shows that a constant is added but not which one.

## The same method under other forms

The steps above keep most forms fixed. These builds start from step 6 and change one form each. The nonce is the same.

### `fragmented-blocks`: one method as a chain of routines

`Calc` becomes a chain of routines. The entry checks its position and calls the first fragment with two values the seed
picked. One of them is written as a sum with a key value. The first fragment does nothing unless it receives exactly
those values. It takes `a` and `b`, adds them, stores the sum and calls the next fragment. That one multiplies and
returns:

```csharp
// The entry after its position check.
num8 = vg53c56f4a02d9.vre1695e0fc63c((ulong)(-4817096410936807912L ^ num), 16008471607262041526UL, A_1);

// The first fragment.
if (A_0 == 9509528458629631229UL && A_1 == 16008471607262041526UL)
{
    ...                                              // take a and b, add, store the sum at location 6
    num16 = vr76dd26698ea9.ry37fda27c061b(-1783595489892205932L, A_2);
}
else
{
    num16 = 429268177UL;
}
```

`block-closures` and `forward-threaded-blocks` differ in how they group blocks and reach the next one. `Calc` has a
single block. Under both of them its work is in one routine much like the step 6 routine. They change more in a method
with branches and loops.

### `operand-stack-and-cells`: temporaries on a stack

Under the default `register-file-and-cells`, the sum goes to location 6 of a register file. Under
`operand-stack-and-cells`, temporaries are on an operand stack in the engine's cells. The sum is pushed and popped
straight back before the multiply. The stack pointer is in the activation's state.

### Three of the Masking forms

The sum `a + b` is masked before it is stored and unmasked when it is read back. These three Masking forms do that with
different relations. The fourth one, `chain-per-site`, puts a random chain of steps in place of one relation. Every
constant comes from the key words the engine derives from its seed. `share` is the word the value was already masked
with:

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
