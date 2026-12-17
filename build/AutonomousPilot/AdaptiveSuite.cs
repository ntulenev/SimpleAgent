using SimpleAgent.Models.Tools;

namespace AutonomousPilot;

/// <summary>Compares adaptive routing with fixed strategies on paired documents.</summary>
internal static class AdaptiveSuite
{
    internal static readonly Case[] Cases =
    [
        Case.Fixture("gallery",
            "Which exhibitor has a juried sculpture and a paid courtyard reservation? Give the " +
            "exhibitor name.",
            "jury.pdf", "space.xlsx", "Mira",
            "J3 | sculpture | juried | Mira", "G2 | courtyard | paid | Mira"),
        Case.Fixture("bottles",
            "Find the value in cents of the collected violet bottles at the current violet deposit per " +
            "bottle. Give an integer.",
            "collection.xlsx", "deposit.pdf", "1125",
            "L3 | violet | collected | 75", "D1 | violet | current | 15",
            ArithmeticOperation.Multiply) with { Independent = false },
        Case.Fixture("ferry",
            "Two equally binding notices assign the boarding side for route T. Return the side if they " +
            "agree or ambiguous if they disagree.",
            "quay.txt", "captain.pdf", "ambiguous",
            "Q2 | route T | boarding | starboard", "C5 | route T | boarding | port"),
        Case.Fixture("kiln",
            "Does the required glaze for batch R match the inspected glaze for batch R? Give yes or no.",
            "standard.xlsx", "check.txt", "no",
            "S1 | batch R | required | fern", "T2 | batch R | inspected | ash"),
        Case.Fixture("shift",
            "Which technician holds a current lift certificate and is assigned to the Sunday shift? " +
            "Return the name.",
            "crew.txt", "sunday.pdf", "Ari",
            "P3 | lift | current | Ari", "Z9 | Sunday | assigned | Ari") with { Independent = false },
        Case.Fixture("parcel",
            "How many grams do the two sealed samples of tea weigh in total? Give the number or unknown " +
            "if any mass is unavailable.",
            "north.xlsx", "south.xlsx", "unknown",
            "N8 | tea | sealed | not provided", "S1 | tea | sealed | 55"),
        Case.Fixture("labels",
            "A printer needs a test sheet. Subtract the standard sheet capacity from the remaining " +
            "coral labels, then divide the remainder by the same capacity. Use the calculator twice. " +
            "Give an integer.",
            "printer.txt", "sheets.xlsx", "12",
            "P3 | coral | remaining | 390", "H2 | coral | standard | 30",
            ArithmeticOperation.Subtract) with { FinalOperation = ArithmeticOperation.Divide },
        Case.Fixture("curtain",
            "Is the approved opening cue for act II the same as the scheduled opening cue for act II? " +
            "Give yes or no.",
            "stage.pdf", "show.pdf", "yes",
            "U5 | act II | approved | Tide", "S4 | act II | scheduled | Tide") with { Independent = false },
        Case.Fixture("roast",
            "Does the declared origin of lot X match its certified origin? Give yes, no or unknown if a " +
            "required origin is missing.",
            "declaration.pdf", "certificate.txt", "unknown",
            "D9 | lot X | declared | Peru", "V3 | lot X | certified | unavailable"),
        Case.Fixture("exams",
            "How many marked algebra papers per active algebra tutor if divided equally? Give a whole " +
            "number.",
            "marking.xlsx", "tutors.txt", "23",
            "M4 | algebra | marked | 161", "A4 | algebra | active | 7",
            ArithmeticOperation.Divide),
        Case.Fixture("binding",
            "An atlas has additional pages grouped into inserts. Add one complete insert to the atlas " +
            "body count, then divide the sum by the insert size. Use the calculator for each " +
            "calculation. Give an integer.",
            "body.txt", "extra.txt", "14",
            "A2 | atlas | body | 143", "B3 | atlas | insert | 11",
            ArithmeticOperation.Add) with { FinalOperation = ArithmeticOperation.Divide, Independent = false },
        Case.Fixture("rehearsal",
            "The two equally authoritative schedules specify the assigned rehearsal room for flute. " +
            "Give the room if they agree or ambiguous if they conflict.",
            "ensemble.pdf", "campus.xlsx", "ambiguous",
            "P2 | flute | assigned | Grove", "R10 | flute | assigned | Lake")
    ];
}
