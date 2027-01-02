# Limitations

This page lists what CyutieVM cannot protect and what behaves differently afterwards. The
[README](../README.md#limitations) has the short version.

"Refused" on this page means the build will not translate something. Sometimes only the method that uses it stays as
ordinary .NET code and the report names it. Otherwise the whole build stops and nothing is written. `Main` always has to
be translated. Anything refused there stops the build, and that includes an async `Main`. The report names the first
problem it found. Fixing one can reveal another.

## What stays readable

- A call to .NET needs real arguments. Anybody who watches .NET or reads the memory of the process sees them.
- A text is an ordinary .NET string from the moment a method that uses it starts. It stays in memory until the program
  ends. Before that it is sealed. The texts of a [password guarded](protections.md#password-guarded-code) method stay
  sealed until the right password is given.

## Memory and arrays

- When a framework call returns an array, the engine makes its own copy. This applies to arrays of strings, characters,
  booleans, numbers, enums and framework classes the program does not derive from (`FileInfo` for example).
  - Writing to the copy does not change the framework's array. Code that writes into the buffer returned by
    `MemoryStream.GetBuffer` will not work.
  - The whole array is copied even if the program only reads its length.
- An `object[]` always stays an ordinary .NET array. Its contents can be read from outside the engine.
- Passing a `string[]` or an array of the program's own classes where an `object[]` is expected makes a new array.
  Writes to the new array do not reach the original.
- An array stored inside an `object[]` and read back as its own type is refused.
- An array of structs returned by the framework stays a .NET array. The build is refused if the program keeps one in a
  field, an array element, a return value or a variable that also holds another array.
- Arrays with three or more dimensions are refused.

## Spans

`Span<T>` and `ReadOnlySpan<T>` work over `stackalloc`, arrays, array literals and strings. Indexing, `Length`, `Slice`,
ranges, `foreach`, `Fill`, `Clear`, `CopyTo`, `ToArray`, `Trim` and turning a span of characters into a string are all
supported. So is `TryFormat` on `int` and `long`.

- `stackalloc` allocates an array on the heap. Using it in a loop allocates every time round.
- A span passed to a framework method is copied. If the method writes to it, the changes are copied back afterwards.
  `MemoryExtensions.Sort` and `Encoding.GetBytes` do this. If the method throws, its changes are lost.
- These are refused:
  - a span returned by a framework method other than `AsSpan` and `Trim`
  - a span over a single variable that the program writes to, `new Span<T>(ref x)`
  - `MemoryMarshal` and pointers into a span
  - a library with a span in its public API
  - in a library, a span over a string such as `text.AsSpan()`

## Collections and LINQ

LINQ over framework types has no special limits. Over a collection or array of the program's own classes and structs,
these methods work:

- filtering and projecting: `Where`, `Select`, `SelectMany`, `Distinct`, `DistinctBy`
- testing and counting: `Count`, `Any`, `All`, `Contains`
- picking elements: `First`, `Last`, `Single`, `ElementAt` and their `OrDefault` forms, `Skip`, `Take`, `SkipWhile`,
  `TakeWhile`
- combining: `Concat`, `Append`, `Prepend`, `Union`, `Except`, `Intersect`, `Zip` with a selector
- ordering: `OrderBy`, `ThenBy` and their descending forms, `Reverse`
- grouping: `GroupBy` and `ToLookup` by a key
- totals: `Sum`, `Min`, `Max`, `Average`, `MinBy`, `MaxBy`, `Aggregate` with a seed
- converting: `ToList`, `ToArray`, `ToHashSet`, `ToDictionary`

`OfType`, `SequenceEqual` and `Aggregate` with a result selector work over classes but not over structs.

`Join`, `GroupJoin`, `Chunk`, `TakeLast`, `SkipLast`, `DefaultIfEmpty`, `Index`, `CountBy`, `UnionBy`, `ExceptBy`, `Zip`
into tuples, and `GroupBy` with an element or result selector are refused.

Two other cases:

- An array of the program's own classes cannot be passed to a framework parameter declared as an array. The exceptions
  are `Array.Sort`, `Reverse`, `IndexOf`, `Exists`, `Find`, `FindIndex` and `Fill`. Passing it as an `IEnumerable<T>`
  works.
- `IEnumerable<int> values = [1, 2, 3]` gives the framework's own read only list. If the elements are the program's own
  structs or classes, it gives a normal list. A cast to `List<T>` can modify that one.

## Types and generics

- Classes are renamed. Anything that prints a type's name prints the new one. That includes the default `ToString`,
  `Name` and `FullName`. Comparisons such as `x.GetType() == typeof(T)` still work.
- The framework is given a stand-in for each of the program's objects. Reflection sees the stand-in's members. Passing
  one of these objects to a serializer (`System.Text.Json`, XML or Newtonsoft) is refused. Other reflection is not
  detected and gives the wrong result.
- Generic math over `INumber<T>` and static interface members works. If a type has no implementation the compiler can
  call directly, the method stays as .NET code.
- Generic virtual methods, a list of `Delegate` and `string.Create` with a callback are refused.
- Some uses of variant interfaces are refused. An example is an `IEnumerable<object>` that might really be an iterator
  over one of the program's own classes.

## Methods and calls

- A delegate made from a method of an interface is refused, as in `Func<int> area = shape.Area` where `shape` is an
  `IShape`. A lambda such as `() => shape.Area()` works.
- Calls through a generic framework interface over one of the program's own structs are refused. An example is
  `IComparable<Money>` where `Money` is a struct.
- `Task.Run` with a delegate that returns one of the program's own structs is refused. So is any other framework method
  given such a delegate. An `async` method may return one of the program's structs or an array of its structs or
  classes. That works with `await`, `Result`, `Task.FromResult`, `Task.WhenAll`, `Task.WhenAny` and
  `TaskCompletionSource`.
- A method that assigns a mutable framework struct through `ref` or `out` stays as .NET code. Calling it from `Main` is
  refused. `List<T>.Enumerator` is such a struct. Calling methods on the struct through the `ref` works. Assigning a
  read only struct such as `decimal`, `DateTime` or `Guid` works too.
- `DllImport` and `LibraryImport` methods work when called from a class. They do not work from `Main`. The import itself
  stays visible as .NET code.
- Unsafe code is refused: pointer arithmetic, explicit struct layout, `__makeref` and block operations such as
  `Unsafe.InitBlock`. Calls through a function pointer are refused if the compiler cannot trace it to one of the
  program's methods.

## Locks

`lock`, `Monitor.Wait` and `Monitor.Pulse` behave normally. So does `lock (this)`. The compiler has to be able to tell
what is being locked. It can be a framework object, an object of one of the program's classes or an `object` field that
only ever contains framework objects such as `new object()`.

## Libraries

CyutieVM is made for programs. Most libraries are refused.

What works from outside is a public static method that takes and returns numbers or `bool`. It may use internal classes,
collections and texts inside. It may throw framework exceptions.

These do not work yet:

- a public class that another assembly creates, and its methods, properties, fields and events
- public methods with a string, an array, a struct, an enum, a collection or one of the library's own types
- public generic methods, public `async` methods and public interfaces

The build is refused if the output would lose a public member. The message names it. A way around it is to put the code
you want to protect into the program that uses the library.

## Protecting part of a program

`--types`, `--methods` and `[selection]` work best with static code. The build is refused if a method you left out reads
a field of a class whose objects live in the engine. C# generates such classes for lambdas, iterators and async methods.
This comes up often in object oriented code.

`Main` is always protected, whatever you select. The build is refused if it uses a lambda or creates an object of one of
your generic classes while the methods of that class are left out. Protecting the whole program avoids both.

## Speed and memory

Code that computes the most is slowed down the most. One level of depth made a loop heavy test about 900 times slower. A
program that is mostly start up was about 21 times slower. Protecting a large program with one level of depth can take
more than 10 GB of memory and more than ten minutes.

With a level of depth, a program that uses `lock` or `Monitor` on its own objects is refused.

## Parser tricks

An assembly built with `--parser-tricks` has only been run with .NET 10 and 11, on Linux and with the Windows runtime
under Wine. Compilers and other build tools cannot read it. See [parser tricks](protections.md#parser-tricks).
