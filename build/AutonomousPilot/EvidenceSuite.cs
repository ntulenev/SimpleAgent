using SimpleAgent.Models.Tools;

namespace AutonomousPilot;

/// <summary>Checks evidence from two files for each answer, including registrations and collections.</summary>
internal static class EvidenceSuite
{
    internal static readonly Case[] Cases =
    [
        Case.Fixture("relayteam",
            "Which cyclist is registered for gravel and has collected a blue bib? Give the rider name.",
            "entries.pdf", "bibs.xlsx", "Sofia",
            "R5 | gravel | registered | Sofia", "B6 | blue | collected | Sofia"),
        Case.Fixture("meal",
            "How many reserved vegan meals remain after subtracting the cancelled vegan meals? Give a " +
            "whole number.",
            "menu.xlsx", "changes.txt", "154",
            "V8 | vegan | reserved | 191", "D5 | vegan | cancelled | 37",
            ArithmeticOperation.Subtract) with { Independent = false },
        Case.Fixture("auction",
            "Two equally binding notices list the assigned desk for lot J. Give the desk if they agree " +
            "or ambiguous if they disagree.",
            "hall.txt", "desks.pdf", "ambiguous",
            "A4 | lot J | assigned | Fir", "M2 | lot J | assigned | Oak"),
        Case.Fixture("fleece",
            "Find the total charge in cents for the inspected merino fleeces at the contracted rate per " +
            "merino fleece. Give an integer.",
            "batch.xlsx", "fees.pdf", "1674",
            "F3 | merino | inspected | 62", "H5 | merino | contracted | 27",
            ArithmeticOperation.Multiply),
        Case.Fixture("pavilion",
            "Does the approved roof for pavilion C match the installed roof for pavilion C? Give yes or " +
            "no.",
            "record.txt", "design.xlsx", "no",
            "X1 | pavilion C | installed | zinc", "Y9 | pavilion C | approved | slate") with { Independent = false },
        Case.Fixture("census",
            "What is the total number of occupied nests recorded in both surveys of the marsh? Give a " +
            "number or unknown if either count is missing.",
            "east.pdf", "west.pdf", "unknown",
            "E2 | marsh | occupied | not provided", "W8 | marsh | occupied | 39"),
        Case.Fixture("cable",
            "Subtract one standard reel length from the available fibre cable, then divide the " +
            "remainder by the same reel length. Use the calculator twice. Give an integer.",
            "warehouse.txt", "reels.xlsx", "18",
            "A2 | fibre | available | 665", "L5 | fibre | standard | 35",
            ArithmeticOperation.Subtract) with { FinalOperation = ArithmeticOperation.Divide },
        Case.Fixture("seminar",
            "Which speaker confirmed an afternoon session and submitted a robotics abstract? Give the " +
            "speaker name.",
            "abstracts.xlsx", "schedule.pdf", "Hugo",
            "S5 | robotics | submitted | Hugo", "T6 | afternoon | confirmed | Hugo") with { Independent = false },
        Case.Fixture("shipping",
            "Is the declared destination of crate M the same as its verified destination? Give yes, no " +
            "or unknown if either destination is missing.",
            "export.pdf", "depot.txt", "unknown",
            "K4 | crate M | declared | York", "G3 | crate M | verified | unavailable"),
        Case.Fixture("canopy",
            "Does the measured shade for panel Q match the requested shade for panel Q? Give yes or no.",
            "design.pdf", "samples.txt", "yes",
            "A2 | panel Q | requested | olive", "C4 | panel Q | measured | olive"),
        Case.Fixture("bulbs",
            "Add one full crate of tulip bulbs to the loose tulip bulbs, then divide the sum by the " +
            "tulip crate capacity. Use the calculator for each operation. Give an integer.",
            "nursery.xlsx", "unit.txt", "15",
            "C5 | tulip | loose | 392", "P2 | tulip | crate | 28",
            ArithmeticOperation.Add) with { FinalOperation = ArithmeticOperation.Divide, Independent = false },
        Case.Fixture("timetable",
            "Two schedules of equal authority specify a mandatory stop for service G. Return the stop " +
            "if they agree or ambiguous if the schedules conflict.",
            "route.pdf", "notice.xlsx", "ambiguous",
            "U7 | service G | mandatory | Hill", "Z4 | service G | mandatory | Park")
    ];
}
