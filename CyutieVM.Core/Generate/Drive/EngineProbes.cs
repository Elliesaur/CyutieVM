using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Suspension;

namespace CyutieVM.Core.Generate.Drive;

/// <summary>The probes a written engine is driven with. Each checks one requirement.</summary>
internal static class EngineProbes
{
    private const long Divided = 0;

    private const long Caught = 0xCA7;

    private const long Missed = 0x115;

    private const long Protected = 0x1;

    private const long PendingOnExit = 0x10;

    private const long PendingOnUnwind = 0x1000;

    private const long Received = 0x100;

    private const long Reaching = 0x4EA;

    private const long Later = 0x5A1;

    private const ulong PassValue = 7;

    private const long UnreadValue = 0xDEAD;

    private const long LandValue = 0xA11;

    private const long FallThroughValue = 0xBAD;

    private const int ChainLength = 160;

    private const ulong StartValue = 0x0303;

    private const ulong StepFactor = 0xC3A5_6E81_2F97_D04BUL;

    private const ulong Scrambling = 0x5350_414E_4E49_4E47;

    private const ulong NestInput = 3;

    private const long StoreValue = 0x5705;

    private const long ResultValue = 0xC0FFEE;

    private const int ReportedStatus = 1;

    private const int Rounds = Pooled + 32;

    private const int Pooled = 2 * Suspensions.MostSlots;

    private static readonly MeaningType Word = WordMasks.Word;

    /// <summary>Gets every probe ordered by dependency.</summary>
    public static IReadOnlyList<EngineProbe> Every { get; } =
    [
        ComputesValue(), WritesUnreadValue(), StoresValue(), ReadsUnwrittenLocation(),
        PointsAtOwnStorage(), AddressAcrossCall(),
        LiveBesideCall(), LiveAcrossCall(), BindsArgsByPosition(), RedirectsControl(),
        SpansTargetTable(), BranchesOnValue(), RedirectsAfterCall(), LiveAcrossRecursion(),
        AcceptsInOneProgram(), AcceptsAcrossCall(),
        StoresReceiverLocation(), RaisesOnNoMatch(),
        RunsFinally(), FaultLeavesEngine(), RejectsReachedWrite(),
        RejectsReachedRead(),
        StoredAcrossStop(),
        StopsPastPool(), ResumedOnce(), CompletionReadsResult()
    ];

    public static EngineProbe? Named(string named)
    {
        foreach (var probe in Every)
            if (string.Equals(probe.Name, named, StringComparison.Ordinal))
                return probe;

        return null;
    }

    private static EngineProbe RejectsReachedWrite()
    {
        var reached = new MeaningValue(0, LifetimeClass.Dynamic, Word);
        var result = new MeaningValue(1, Word, (long)PassValue);

        return new EngineProbe
        {
            Name = "refuses-a-write-into-a-reached-location",
            Purpose = "whether the drive refuses a write naming a reached location as its destination",
            Inputs = [],
            ExpectedValue = PassValue,
            RefusalReason = "A write names a location the program reaches",
            Programs =
            [
                new MeaningProgram
                {
                    Id = 0,
                    IsEntry = true,
                    Result = result,
                    Reaches = [reached],
                    Operations =
                    [
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Write, Operands = [new MeaningValue(2, Word, 0x3A)], Result = reached
                        },
                        new MeaningOp { Effect = MeaningEffect.Return, Operands = [result] }
                    ]
                }
            ]
        };
    }

    private static EngineProbe RejectsReachedRead()
    {
        var reached = new MeaningValue(0, LifetimeClass.Dynamic, Word);
        var result = new MeaningValue(1, LifetimeClass.Temporary, Word);

        return new EngineProbe
        {
            Name = "refuses-a-read-through-a-reached-location",
            Purpose = "whether the drive refuses a read naming a reached location as its address",
            Inputs = [],
            ExpectedValue = 0,
            RefusalReason = "A read names a location the program reaches",
            Programs =
            [
                new MeaningProgram
                {
                    Id = 0,
                    IsEntry = true,
                    Result = result,
                    Reaches = [reached],
                    Operations =
                    [
                        new MeaningOp { Effect = MeaningEffect.Read, Operands = [reached], Result = result },
                        new MeaningOp { Effect = MeaningEffect.Return, Operands = [result] }
                    ]
                }
            ]
        };
    }

    private static EngineProbe ComputesValue()
    {
        var result = new MeaningValue(0, LifetimeClass.Temporary, Word);

        return new EngineProbe
        {
            Name = "computes-a-word",
            Purpose = "whether a written engine runs and returns the value its one operation computes",
            Inputs = [],
            ExpectedValue = 0x55,
            Programs =
            [
                new MeaningProgram
                {
                    Id = 0,
                    IsEntry = true,
                    Result = result,
                    Operations =
                    [
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Add,
                            Operands = [new MeaningValue(1, Word, 0x51), new MeaningValue(2, Word, 0x04)],
                            Result = result
                        },
                        new MeaningOp { Effect = MeaningEffect.Return, Operands = [result] }
                    ]
                }
            ]
        };
    }

    private static EngineProbe WritesUnreadValue()
    {
        var result = new MeaningValue(0, LifetimeClass.Temporary, Word);
        var dropped = new MeaningValue(1, LifetimeClass.Temporary, Word);

        return new EngineProbe
        {
            Name = "writes-a-value-nothing-reads",
            Purpose = "whether a value nothing reads keeps off the location of a value live across its write",
            Inputs = [],
            ExpectedValue = PassValue * 2,
            DefectValue = (ulong)UnreadValue,
            DefectMeaning = "the value nothing reads took the location the result is stored in",
            Programs =
            [
                new MeaningProgram
                {
                    Id = 0,
                    IsEntry = true,
                    Result = result,
                    Operations =
                    [
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Add,
                            Operands =
                            [
                                new MeaningValue(2, Word, (long)PassValue), new MeaningValue(3, Word, (long)PassValue)
                            ],
                            Result = result
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Add,
                            Operands = [new MeaningValue(4, Word, UnreadValue), new MeaningValue(5, Word, 0)],
                            Result = dropped
                        },
                        new MeaningOp { Effect = MeaningEffect.Return, Operands = [result] }
                    ]
                }
            ]
        };
    }

    private static EngineProbe StoresValue()
    {
        var input = new MeaningValue(10, LifetimeClass.Activation, Word);
        var held = new MeaningValue(0, LifetimeClass.Activation, Word);

        return new EngineProbe
        {
            Name = "holds-a-value",
            Purpose = "whether a value of the activation class survives being written and read back",
            Inputs = [PassValue],
            ExpectedValue = PassValue * 2,
            Programs =
            [
                new MeaningProgram
                {
                    Id = 0,
                    IsEntry = true,
                    Parameters = [input],
                    Result = held,
                    Operations =
                    [
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Add, Operands = [input, input], Result = held
                        },
                        new MeaningOp { Effect = MeaningEffect.Return, Operands = [held] }
                    ]
                }
            ]
        };
    }

    private static EngineProbe ReadsUnwrittenLocation()
    {
        var taken = new MeaningValue(0, LifetimeClass.Temporary, MeaningType.Flag);
        var never = new MeaningValue(1, LifetimeClass.Dynamic, Word);

        return new EngineProbe
        {
            Name = "reads-a-location-nothing-wrote",
            Purpose = "whether a location of the dynamic class no path reaching a read of it wrote means nothing",
            Inputs = [],
            ExpectedValue = 0,
            DefectValue = (ulong)LandValue,
            DefectMeaning = "control took the arm the program does not reach and the result is what that arm wrote",
            Programs =
            [
                new MeaningProgram
                {
                    Id = 0,
                    IsEntry = true,
                    Result = never,
                    Operations =
                    [
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Compare,
                            Relation = MeaningRelation.NotEqual,
                            Operands = [new MeaningValue(2, Word, 1), new MeaningValue(3, Word, 1)],
                            Result = taken,
                            Control = new MeaningControl([(2, taken, true), (1, null, false)])
                        },
                        new MeaningOp { Effect = MeaningEffect.Return, Operands = [never] },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Write,
                            Operands = [new MeaningValue(4, Word, LandValue)],
                            Result = never
                        },
                        new MeaningOp { Effect = MeaningEffect.Return, Operands = [never] }
                    ]
                }
            ]
        };
    }

    private static EngineProbe PointsAtOwnStorage()
    {
        var input = new MeaningValue(10, LifetimeClass.Activation, Word);
        var moved = new MeaningValue(0, LifetimeClass.Temporary, Word);
        var stepped = new MeaningValue(1, LifetimeClass.Temporary, Word);
        var low = new MeaningValue(2, LifetimeClass.Activation, Word);
        var high = new MeaningValue(3, LifetimeClass.Activation, Word);
        var total = new MeaningValue(4, LifetimeClass.Activation, Word);
        var first = MeaningValue.Addressing(5, Word, 0);

        return new EngineProbe
        {
            Name = "points-at-its-own-storage",
            Purpose = "whether values written through the addresses of an activation's own storage read back",
            Inputs = [PassValue],
            ExpectedValue = (PassValue * 2) + 1,
            Programs =
            [
                new MeaningProgram
                {
                    Id = 0,
                    IsEntry = true,
                    AddressedPositions = 2,
                    Parameters = [input],
                    Result = total,
                    Operations =
                    [
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Add,
                            Operands = [first, new MeaningValue(6, Word, 1)],
                            Result = moved
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Add,
                            Operands = [input, new MeaningValue(7, Word, 1)],
                            Result = stepped
                        },
                        new MeaningOp { Effect = MeaningEffect.Write, Operands = [first, input] },
                        new MeaningOp { Effect = MeaningEffect.Write, Operands = [moved, stepped] },
                        new MeaningOp { Effect = MeaningEffect.Read, Operands = [first], Result = low },
                        new MeaningOp { Effect = MeaningEffect.Read, Operands = [moved], Result = high },
                        new MeaningOp { Effect = MeaningEffect.Add, Operands = [low, high], Result = total },
                        new MeaningOp { Effect = MeaningEffect.Return, Operands = [total] }
                    ]
                }
            ]
        };
    }

    private static EngineProbe AddressAcrossCall()
    {
        var input = new MeaningValue(10, LifetimeClass.Activation, Word);
        var read = new MeaningValue(0, LifetimeClass.Activation, Word);
        var pointed = MeaningValue.Addressing(1, Word, 3);
        var passed = new MeaningValue(20, LifetimeClass.Activation, Word);
        var received = new MeaningValue(21, LifetimeClass.Activation, Word);
        var doubled = new MeaningValue(22, LifetimeClass.Temporary, Word);

        return new EngineProbe
        {
            Name = "pointed-across-a-call",
            Purpose = "what a caller reads where a callee wrote through the address it was passed",
            Inputs = [PassValue],
            ExpectedValue = PassValue * 2,
            DefectValue = PassValue,
            DefectMeaning = "the callee wrote into its own activation instead of the caller's",
            Programs =
            [
                new MeaningProgram
                {
                    Id = 0,
                    IsEntry = true,
                    AddressedPositions = 4,
                    Parameters = [input],
                    Result = read,
                    Operations =
                    [
                        new MeaningOp { Effect = MeaningEffect.Write, Operands = [pointed, input] },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Invoke, Callee = 1, Operands = [pointed, input]
                        },
                        new MeaningOp { Effect = MeaningEffect.Read, Operands = [pointed], Result = read },
                        new MeaningOp { Effect = MeaningEffect.Return, Operands = [read] }
                    ]
                },
                new MeaningProgram
                {
                    Id = 1,
                    Parameters = [passed, received],
                    Operations =
                    [
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Add, Operands = [received, received], Result = doubled
                        },
                        new MeaningOp { Effect = MeaningEffect.Write, Operands = [passed, doubled] },
                        new MeaningOp { Effect = MeaningEffect.Return }
                    ]
                }
            ]
        };
    }

    private static EngineProbe LiveAcrossCall()
    {
        return new EngineProbe
        {
            Name = "held-across-a-call",
            Purpose = "what a caller's activation lifetime value reads where the callee places one too",
            Inputs = [PassValue],
            ExpectedValue = PassValue * 2,
            DefectValue = PassValue,
            DefectMeaning = "the callee's own value occupied the location the caller's did",
            Programs = Calling(true)
        };
    }

    private static EngineProbe LiveBesideCall()
    {
        return new EngineProbe
        {
            Name = "held-beside-a-call",
            Purpose = "what a caller's activation lifetime value reads where the callee places none",
            Inputs = [PassValue],
            ExpectedValue = PassValue + 1,
            Programs = Calling(false)
        };
    }

    private static IReadOnlyList<MeaningProgram> Calling(bool collided)
    {
        var input = new MeaningValue(10, LifetimeClass.Activation, Word);
        var doubled = new MeaningValue(0, LifetimeClass.Activation, Word);
        var stepped = new MeaningValue(1, LifetimeClass.Activation, Word);
        var received = new MeaningValue(0, LifetimeClass.Activation, Word);

        return
        [
            new MeaningProgram
            {
                Id = 0,
                IsEntry = true,
                Parameters = [input],
                Result = collided ? doubled : stepped,
                Operations =
                [
                    new MeaningOp
                    {
                        Effect = MeaningEffect.Add, Operands = [input, input], Result = doubled
                    },
                    new MeaningOp
                    {
                        Effect = MeaningEffect.Add,
                        Operands = [input, new MeaningValue(2, Word, 1)],
                        Result = stepped
                    },
                    new MeaningOp { Effect = MeaningEffect.Invoke, Callee = 1, Operands = [input] },
                    new MeaningOp
                    {
                        Effect = MeaningEffect.Return, Operands = [collided ? doubled : stepped]
                    }
                ]
            },
            new MeaningProgram
            {
                Id = 1,
                Parameters = [received],
                Operations = [new MeaningOp { Effect = MeaningEffect.Return }]
            }
        ];
    }

    private static EngineProbe BindsArgsByPosition()
    {
        var input = new MeaningValue(10, LifetimeClass.Activation, Word);
        var result = new MeaningValue(11, LifetimeClass.Activation, Word);
        var decoy = new MeaningValue(12, Word, LandValue);
        var first = new MeaningValue(0, LifetimeClass.Activation, Word);
        var last = new MeaningValue(1, LifetimeClass.Activation, Word);
        var doubled = new MeaningValue(2, LifetimeClass.Activation, Word);

        return new EngineProbe
        {
            Name = "binds-each-argument-at-its-own-position",
            Purpose = "whether a callee reading its last argument alone reads the argument the caller passed last",
            Inputs = [PassValue],
            ExpectedValue = PassValue * 2,
            DefectValue = (ulong)LandValue * 2,
            DefectMeaning = "the callee read the argument the caller passed first and its positions differ from the "
                + "caller's",
            Programs =
            [
                new MeaningProgram
                {
                    Id = 0,
                    IsEntry = true,
                    Parameters = [input],
                    Result = result,
                    Operations =
                    [
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Invoke,
                            Callee = 1,
                            Operands = [decoy, input],
                            Result = result
                        },
                        new MeaningOp { Effect = MeaningEffect.Return, Operands = [result] }
                    ]
                },
                new MeaningProgram
                {
                    Id = 1,
                    Parameters = [first, last],
                    Result = doubled,
                    Operations =
                    [
                        new MeaningOp { Effect = MeaningEffect.Add, Operands = [last, last], Result = doubled },
                        new MeaningOp { Effect = MeaningEffect.Return, Operands = [doubled] }
                    ]
                }
            ]
        };
    }

    private static EngineProbe BranchesOnValue()
    {
        var taken = new MeaningValue(0, LifetimeClass.Temporary, MeaningType.Flag);
        var one = new MeaningValue(1, Word, 1);

        return new EngineProbe
        {
            Name = "branches-on-a-word",
            Purpose = "whether a redirection taken on a computed word lands at the operation the program named",
            Inputs = [],
            ExpectedValue = (ulong)LandValue,
            DefectValue = (ulong)FallThroughValue,
            DefectMeaning = "control took the arm the program falls through to and lost the conditional destination",
            Programs =
            [
                new MeaningProgram
                {
                    Id = 0,
                    IsEntry = true,
                    Operations =
                    [
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Compare,
                            Relation = MeaningRelation.Equal,
                            Operands = [one, one],
                            Result = taken,
                            Control = new MeaningControl([(2, taken, true), (1, null, false)])
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Return, Operands = [new MeaningValue(2, Word, FallThroughValue)]
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Return, Operands = [new MeaningValue(3, Word, LandValue)]
                        }
                    ]
                }
            ]
        };
    }

    private static EngineProbe RedirectsAfterCall()
    {
        return new EngineProbe
        {
            Name = "redirects-after-a-call",
            Purpose = "whether a redirection set by one invocation lands where the program specified",
            Inputs = [],
            ExpectedValue = (ulong)LandValue,
            DefectValue = 0,
            DefectMeaning = "the destination was folded against a position control had left and reached no operation",
            Programs =
            [
                new MeaningProgram
                {
                    Id = 0,
                    IsEntry = true,
                    Operations =
                    [
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Invoke,
                            Callee = 1,
                            Control = new MeaningControl([(2, null, false)])
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Return, Operands = [new MeaningValue(1, Word, FallThroughValue)]
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Return, Operands = [new MeaningValue(2, Word, LandValue)]
                        }
                    ]
                },
                new MeaningProgram
                {
                    Id = 1,
                    Operations = [new MeaningOp { Effect = MeaningEffect.Return }]
                }
            ]
        };
    }

    private static EngineProbe LiveAcrossRecursion()
    {
        var depth = new MeaningValue(10, LifetimeClass.Activation, Word);
        var held = new MeaningValue(0, LifetimeClass.Activation, Word);
        var deepest = new MeaningValue(1, LifetimeClass.Temporary, MeaningType.Flag);
        var beneath = new MeaningValue(2, LifetimeClass.Temporary, Word);

        return new EngineProbe
        {
            Name = "held-across-recursion",
            Purpose = "what a value one activation holds reads where a deeper activation of its own program holds one",
            Inputs = [NestInput],
            ExpectedValue = NestInput * 2,
            DefectValue = 0,
            DefectMeaning = "a deeper activation of the same program used the location its caller stored a value in",
            Programs =
            [
                new MeaningProgram
                {
                    Id = 0,
                    IsEntry = true,
                    Parameters = [depth],
                    Result = held,
                    Operations =
                    [
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Add, Operands = [depth, depth], Result = held
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Compare,
                            Relation = MeaningRelation.Equal,
                            Operands = [depth, new MeaningValue(3, Word, 0)],
                            Result = deepest,
                            Control = new MeaningControl([(4, deepest, true), (2, null, false)])
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Subtract,
                            Operands = [depth, new MeaningValue(4, Word, 1)],
                            Result = beneath
                        },
                        new MeaningOp { Effect = MeaningEffect.Invoke, Callee = 0, Operands = [beneath] },
                        new MeaningOp { Effect = MeaningEffect.Return, Operands = [held] }
                    ]
                }
            ]
        };
    }

    private static EngineProbe RedirectsControl()
    {
        var stepped = new MeaningValue(0, LifetimeClass.Temporary, Word);

        return new EngineProbe
        {
            Name = "redirects-control",
            Purpose = "whether a redirection lands at the operation the program named",
            Inputs = [],
            ExpectedValue = (ulong)LandValue,
            DefectValue = (ulong)FallThroughValue,
            DefectMeaning = "control continued to the operation the redirection was written to skip",
            Programs =
            [
                new MeaningProgram
                {
                    Id = 0,
                    IsEntry = true,
                    Operations =
                    [
                        new MeaningOp { Effect = MeaningEffect.Invoke, Callee = 1 },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Add,
                            Operands = [new MeaningValue(1, Word, 0), new MeaningValue(2, Word, 0)],
                            Result = stepped,
                            Control = new MeaningControl([(3, null, false)])
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Return, Operands = [new MeaningValue(3, Word, FallThroughValue)]
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Return, Operands = [new MeaningValue(4, Word, LandValue)]
                        }
                    ]
                },
                new MeaningProgram
                {
                    Id = 1,
                    Operations = [new MeaningOp { Effect = MeaningEffect.Return }]
                }
            ]
        };
    }

    private static EngineProbe SpansTargetTable()
    {
        var order = Scrambled(ChainLength);
        var accumulated = new MeaningValue(0, LifetimeClass.Activation, Word);
        List<MeaningOp> operations =
        [
            new MeaningOp { Effect = MeaningEffect.Invoke, Callee = 1 },
            new MeaningOp
            {
                Effect = MeaningEffect.Add,
                Operands = [new MeaningValue(1, Word, 0x0101), new MeaningValue(2, Word, 0x0202)],
                Result = accumulated,
                Control = new MeaningControl([(Position(order[0]), null, false)])
            }
        ];

        for (var block = 0; block < ChainLength; block++)
            operations.Add(
                new MeaningOp
                {
                    Effect = MeaningEffect.Subtract,
                    Operands = [new MeaningValue(ChainLength + block, Word, StepValue(block)), accumulated],
                    Result = accumulated,
                    Control = new MeaningControl([(Visited(order, block), null, false)])
                });

        operations.Add(new MeaningOp { Effect = MeaningEffect.Return, Operands = [accumulated] });

        return new EngineProbe
        {
            Name = "spans-a-target-table",
            Purpose = "whether every destination in a chain of blocks lands at the block the chain specifies",
            Inputs = [],
            ExpectedValue = Result(order),
            Programs =
            [
                new MeaningProgram
                {
                    Id = 0, IsEntry = true, Result = accumulated, Operations = operations
                },
                new MeaningProgram
                {
                    Id = 1,
                    Operations = [new MeaningOp { Effect = MeaningEffect.Return }]
                }
            ]
        };
    }

    private static EngineProbe AcceptsInOneProgram()
    {
        var caught = new MeaningValue(0, LifetimeClass.Activation, Word);

        return new EngineProbe
        {
            Name = "accepts-in-one-program",
            Purpose = "whether a fault raised in a program reaches a receiver that program wraps around it",
            Inputs = [],
            ExpectedValue = (ulong)Caught,
            DefectValue = (ulong)Missed,
            DefectMeaning = "control continued past the raise without reaching the receiver",
            Programs =
            [
                new MeaningProgram
                {
                    Id = 0,
                    IsEntry = true,
                    Regions = [new MeaningRegion { Receiver = 3 }],
                    Operations =
                    [
                        new MeaningOp { Effect = MeaningEffect.Invoke, Callee = 1 },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Raise,
                            Operands = [new MeaningValue(1, Word, Divided)],
                            CanFault = true,
                            EnclosingRegion = 0,
                            Handler = 3
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Return, Operands = [new MeaningValue(2, Word, Missed)]
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Accept,
                            Operands = [new MeaningValue(3, Word, Divided)],
                            Result = caught
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Return, Operands = [new MeaningValue(4, Word, Caught)]
                        }
                    ]
                },
                ReturningProgram(1)
            ]
        };
    }

    private static EngineProbe StoresReceiverLocation()
    {
        var kept = new MeaningValue(0, LifetimeClass.Activation, Word);

        return new EngineProbe
        {
            Name = "keeps-a-location-its-receiver-reads",
            Purpose = "whether a receiver reads what the region it wraps stored where the fault was taken",
            Inputs = [],
            ExpectedValue = (ulong)Reaching,
            DefectValue = (ulong)Later,
            DefectMeaning = "the receiver read the location a write the fault skipped would have left",
            Programs =
            [
                new MeaningProgram
                {
                    Id = 0,
                    IsEntry = true,
                    Regions = [new MeaningRegion { Receiver = 4 }],
                    Operations =
                    [
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Write,
                            Operands = [new MeaningValue(1, Word, Reaching)],
                            Result = kept,
                            EnclosingRegion = 0
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Raise,
                            Operands = [new MeaningValue(2, Word, Divided)],
                            CanFault = true,
                            EnclosingRegion = 0,
                            Handler = 4
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Write,
                            Operands = [new MeaningValue(3, Word, Later)],
                            Result = kept,
                            EnclosingRegion = 0
                        },
                        new MeaningOp { Effect = MeaningEffect.Return, Operands = [kept] },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Accept,
                            Operands = [new MeaningValue(4, Word, Divided)],
                            Result = new MeaningValue(5, LifetimeClass.Activation, Word)
                        },
                        new MeaningOp { Effect = MeaningEffect.Return, Operands = [kept] }
                    ]
                }
            ]
        };
    }

    private static EngineProbe RaisesOnNoMatch()
    {
        var told = new MeaningValue(0, LifetimeClass.Temporary, Word);

        return new EngineProbe
        {
            Name = "raises-where-a-distinction-answers-nothing",
            Purpose = "whether a raise skipped on a distinction's result is taken where that result is empty",
            Inputs = [],
            ExpectedValue = (ulong)Caught,
            DefectValue = (ulong)Missed,
            DefectMeaning = "control went past the raise and an empty result was read as the check passing",
            Programs =
            [
                new MeaningProgram
                {
                    Id = 0,
                    IsEntry = true,
                    Regions = [new MeaningRegion { Receiver = 3 }],
                    Operations =
                    [
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Distinguish,
                            Operands = [new MeaningValue(1, Word, 0)],
                            Result = told,
                            EnclosingRegion = 0
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Raise,
                            Operands = [new MeaningValue(2, Word, Divided)],
                            CanFault = true,
                            EnclosingRegion = 0,
                            Handler = 3,
                            Control = new MeaningControl([(2, told, true)])
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Return, Operands = [new MeaningValue(3, Word, Missed)]
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Accept,
                            Operands = [new MeaningValue(4, Word, Divided)],
                            Result = new MeaningValue(5, LifetimeClass.Activation, Word)
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Return, Operands = [new MeaningValue(6, Word, Caught)]
                        }
                    ]
                }
            ]
        };
    }

    private static EngineProbe AcceptsAcrossCall()
    {
        var caught = new MeaningValue(0, LifetimeClass.Activation, Word);

        return new EngineProbe
        {
            Name = "accepts-across-a-call",
            Purpose = "whether a fault raised in a callee reaches a receiver the caller wraps around the call",
            Inputs = [],
            ExpectedValue = (ulong)Caught,
            DefectValue = (ulong)Missed,
            DefectMeaning = "the callee returned, the caller continued and the fault left no activation",
            Programs =
            [
                new MeaningProgram
                {
                    Id = 0,
                    IsEntry = true,
                    Regions = [new MeaningRegion { Receiver = 2 }],
                    Operations =
                    [
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Invoke,
                            Callee = 1,
                            CanFault = true,
                            EnclosingRegion = 0,
                            Handler = 2
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Return, Operands = [new MeaningValue(1, Word, Missed)]
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Accept,
                            Operands = [new MeaningValue(2, Word, Divided)],
                            Result = caught
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Return, Operands = [new MeaningValue(3, Word, Caught)]
                        }
                    ]
                },
                new MeaningProgram
                {
                    Id = 1,
                    Operations =
                    [
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Raise,
                            Operands = [new MeaningValue(0, Word, Divided)],
                            CanFault = true
                        }
                    ]
                }
            ]
        };
    }

    private static EngineProbe RunsFinally()
    {
        var held = new MeaningValue(0, LifetimeClass.Activation, Word);
        var caught = new MeaningValue(1, LifetimeClass.Activation, Word);
        var nothing = new MeaningValue(2, Word, 0);
        var unwound = new MeaningValue(10, Word, 1);
        var entered = new MeaningValue(17, LifetimeClass.Activation, MeaningType.Flag);
        MeaningValue[] kept =
        [
            new(11, LifetimeClass.Activation, Word),
            new(12, LifetimeClass.Activation, Word),
            new(13, LifetimeClass.Activation, Word)
        ];

        return new EngineProbe
        {
            Name = "runs-an-obligation",
            Purpose = "whether the run an activation requires runs once on normal exit and once on a fault",
            Inputs = [],
            ExpectedValue = (ulong)(Protected + PendingOnExit + PendingOnUnwind + Received),
            DefectValue = (ulong)(Protected + PendingOnExit + Received),
            DefectMeaning = "the run required by the region the fault left never ran",
            Programs =
            [
                new MeaningProgram
                {
                    Id = 0,
                    IsEntry = true,
                    Result = held,
                    Regions =
                    [
                        new MeaningRegion { Receiver = 4, Pending = 4 },
                        new MeaningRegion { Receiver = 8, Pending = 8, Enclosing = 2 },
                        new MeaningRegion { Receiver = 14 }
                    ],
                    Operations =
                    [
                        new MeaningOp { Effect = MeaningEffect.Invoke, Callee = 1 },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Add, Operands = [nothing, nothing], Result = held
                        },
                        new MeaningOp { Effect = MeaningEffect.Enter, EnclosingRegion = 0 },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Add,
                            Operands = [held, new MeaningValue(3, Word, Protected)],
                            Result = held,
                            EnclosingRegion = 0,
                            Control = new MeaningControl([(4, null, false)])
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Add,
                            Operands = [held, new MeaningValue(4, Word, PendingOnExit)],
                            Result = held,
                            EnclosingRegion = 0
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Leave,
                            Operands = [new MeaningValue(9, Word, 0), nothing, nothing, nothing],
                            EnclosingRegion = 0,
                            Control = new MeaningControl([(6, null, false)])
                        },
                        new MeaningOp { Effect = MeaningEffect.Enter, EnclosingRegion = 1 },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Raise,
                            Operands = [new MeaningValue(5, Word, Divided)],
                            CanFault = true,
                            EnclosingRegion = 1,
                            Handler = 8
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Compare,
                            Operands = [nothing, nothing],
                            Result = entered,
                            Relation = MeaningRelation.Equal,
                            EnclosingRegion = 1
                        },
                        Holds(entered, kept, FaultPart.Carrier, 14, 1),
                        Holds(entered, kept, FaultPart.Object, 15, 1),
                        Holds(entered, kept, FaultPart.Receiver, 16, 1),
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Add,
                            Operands = [held, new MeaningValue(6, Word, PendingOnUnwind)],
                            Result = held,
                            EnclosingRegion = 1
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Leave,
                            Operands = [unwound, .. kept],
                            EnclosingRegion = 1,
                            Control = new MeaningControl([(16, null, false)])
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Accept,
                            Operands = [new MeaningValue(7, Word, Divided)],
                            Result = caught
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Add,
                            Operands = [held, new MeaningValue(8, Word, Received)],
                            Result = held,
                            Control = new MeaningControl([(16, null, false)])
                        },
                        new MeaningOp { Effect = MeaningEffect.Return, Operands = [held] }
                    ]
                },
                ReturningProgram(1)
            ]
        };
    }

    private static EngineProbe FaultLeavesEngine()
    {
        return new EngineProbe
        {
            Name = "fault-leaves-the-machine",
            Purpose = "whether a fault no receiver accepts leaves the machine as a fault",
            Inputs = [],
            ExpectedValue = 0,
            HasEscapingFault = true,
            Programs =
            [
                new MeaningProgram
                {
                    Id = 0,
                    IsEntry = true,
                    Operations =
                    [
                        new MeaningOp { Effect = MeaningEffect.Invoke, Callee = 1 },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Raise,
                            Operands = [new MeaningValue(0, Word, Divided)],
                            CanFault = true
                        }
                    ]
                },
                ReturningProgram(1)
            ]
        };
    }

    private static EngineProbe StoredAcrossStop()
    {
        var input = new MeaningValue(10, LifetimeClass.Activation, Word);
        var carried = new MeaningValue(11, LifetimeClass.Activation, MeaningType.Flag);
        var held = new MeaningValue(12, LifetimeClass.Activation, Word);
        var named = new MeaningValue(13, LifetimeClass.Temporary, Word);

        return new EngineProbe
        {
            Name = "holds-across-a-stop",
            Purpose = "whether a value the stopped activation stored reads back once the host resumes it",
            Inputs = [PassValue],
            ExpectedValue = PassValue * 2,
            IsResumed = true,
            Status = ReportedStatus,
            Programs =
            [
                new MeaningProgram
                {
                    Id = 0,
                    IsEntry = true,
                    Parameters = [input],
                    Operations =
                    [
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Compare,
                            Relation = MeaningRelation.Equal,
                            Operands = [input, new MeaningValue(14, Word, StoreValue)],
                            Result = carried,
                            Control = new MeaningControl([(5, carried, true), (1, null, false)])
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Add, Operands = [input, input], Result = held
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Add,
                            Operands = [new MeaningValue(15, Word, StoreValue), new MeaningValue(16, Word, 0)],
                            Result = input
                        },
                        Stopping(named),
                        new MeaningOp { Effect = MeaningEffect.Return, Operands = [named] },
                        new MeaningOp { Effect = MeaningEffect.Return, Operands = [held] }
                    ]
                }
            ]
        };
    }

    private static EngineProbe StopsPastPool()
    {
        var driven = StoredAcrossStop();

        return new EngineProbe
        {
            Name = "stops-past-the-pool",
            Purpose = $"whether {Rounds} stops over one run keep returning with a pool that stores at most {Pooled}",
            Inputs = driven.Inputs,
            ExpectedValue = driven.ExpectedValue,
            IsResumed = true,
            Status = ReportedStatus,
            RepeatCount = Rounds,
            Programs = driven.Programs
        };
    }

    private static EngineProbe ResumedOnce()
    {
        var input = new MeaningValue(20, LifetimeClass.Activation, Word);
        var carried = new MeaningValue(21, LifetimeClass.Activation, MeaningType.Flag);
        var ran = new MeaningValue(22, LifetimeClass.Dynamic, Word);
        var named = new MeaningValue(23, LifetimeClass.Temporary, Word);

        return new EngineProbe
        {
            Name = "resumed-once-through-the-face",
            Purpose = "whether carrying a stopped activation on through the face runs its body once",
            Inputs = [PassValue],
            ExpectedValue = 1,
            IsResumed = true,
            Status = ReportedStatus,
            Programs =
            [
                new MeaningProgram
                {
                    Id = 0,
                    IsEntry = true,
                    Parameters = [input],
                    Operations =
                    [
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Compare,
                            Relation = MeaningRelation.Equal,
                            Operands = [input, new MeaningValue(24, Word, StoreValue)],
                            Result = carried,
                            Control = new MeaningControl([(5, carried, true), (1, null, false)])
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Add,
                            Operands = [new MeaningValue(25, Word, 0), new MeaningValue(26, Word, 0)],
                            Result = ran
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Add,
                            Operands = [new MeaningValue(27, Word, StoreValue), new MeaningValue(28, Word, 0)],
                            Result = input
                        },
                        Stopping(named),
                        new MeaningOp { Effect = MeaningEffect.Return, Operands = [named] },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Add,
                            Operands = [ran, new MeaningValue(29, Word, 1)],
                            Result = ran
                        },
                        new MeaningOp { Effect = MeaningEffect.Return, Operands = [ran] }
                    ]
                }
            ]
        };
    }

    private static EngineProbe CompletionReadsResult()
    {
        var input = new MeaningValue(30, LifetimeClass.Activation, Word);
        var carried = new MeaningValue(31, LifetimeClass.Activation, MeaningType.Flag);
        var result = new MeaningValue(32, LifetimeClass.Activation, Word);
        var named = new MeaningValue(33, LifetimeClass.Temporary, Word);

        return new EngineProbe
        {
            Name = "completion-reads-the-answer",
            Purpose = "whether a completion returns what the activation it names produced and reports success",
            Inputs = [PassValue],
            ExpectedValue = unchecked((ulong)(ResultValue + StoreValue)),
            IsResumed = true,
            Status = ReportedStatus,
            Programs =
            [
                new MeaningProgram
                {
                    Id = 0,
                    IsEntry = true,
                    Parameters = [input],
                    Operations =
                    [
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Compare,
                            Relation = MeaningRelation.Equal,
                            Operands = [input, new MeaningValue(34, Word, StoreValue)],
                            Result = carried,
                            Control = new MeaningControl([(4, carried, true), (1, null, false)])
                        },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Add,
                            Operands = [new MeaningValue(35, Word, StoreValue), new MeaningValue(36, Word, 0)],
                            Result = input
                        },
                        Stopping(named),
                        new MeaningOp { Effect = MeaningEffect.Return, Operands = [named] },
                        new MeaningOp
                        {
                            Effect = MeaningEffect.Add,
                            Operands = [input, new MeaningValue(37, Word, ResultValue)],
                            Result = result
                        },
                        new MeaningOp { Effect = MeaningEffect.Return, Operands = [result] }
                    ]
                }
            ]
        };
    }

    private static MeaningOp Stopping(MeaningValue named)
    {
        return new MeaningOp
        {
            Effect = MeaningEffect.Suspend,
            Operands = [new MeaningValue(9, Word, 0)],
            HostObjectArguments = [true],
            ReturnsHostValue = false,
            HostCall = HostSuspension.HostCall,
            Resumption = 0,
            Result = named
        };
    }

    private static MeaningOp Holds(
        MeaningValue entered, IReadOnlyList<MeaningValue> kept, FaultPart part, int named, int region)
    {
        return new MeaningOp
        {
            Effect = MeaningEffect.Hold,
            Operands = [entered, new MeaningValue(named, Word, (int)part)],
            Result = kept[(int)part],
            EnclosingRegion = region
        };
    }

    private static MeaningProgram ReturningProgram(int id)
    {
        return new MeaningProgram
        {
            Id = id,
            Operations = [new MeaningOp { Effect = MeaningEffect.Return }]
        };
    }

    private static ulong Result(IReadOnlyList<int> order)
    {
        var reached = StartValue;
        foreach (var block in order) reached = unchecked((ulong)StepValue(block) - reached);

        return reached;
    }

    private static long StepValue(int block)
    {
        return unchecked((long)(StepFactor * (ulong)(block + 1)));
    }

    private static int Position(int block)
    {
        return block + 2;
    }

    private static int Visited(IReadOnlyList<int> order, int block)
    {
        for (var at = 0; at < order.Count; at++)
        {
            if (order[at] != block) continue;

            return at + 1 < order.Count ? Position(order[at + 1]) : ChainLength + 2;
        }

        throw new ArgumentOutOfRangeException(
            nameof(block), block, "The block does not appear in the visiting order.");
    }

    private static int[] Scrambled(int blocks)
    {
        var order = Enumerable.Range(0, blocks).ToArray();
        new SeededRandom(Scrambling).Shuffle<int>(order);

        return order;
    }
}
