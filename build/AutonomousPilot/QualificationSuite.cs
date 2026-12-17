using SimpleAgent.Models.Tools;

namespace AutonomousPilot;

/// <summary>Qualifies strategies on cross-file decisions such as comparing approved and applied finishes.</summary>
internal static class QualificationSuite
{
    internal static readonly Case[] Cases =
    [
        Case.Fixture("mural",
            "Does the approved finish for mural H match the applied finish for mural H? Give yes or no.",
            "approval.pdf", "finishes.xlsx", "no",
            "A7 | mural H | approved | matte", "F6 | mural H | applied | satin"),
        Case.Fixture("guides",
            "Which guide is licensed for kayaking and has accepted the sunrise tour? Give the guide " +
            "name.",
            "licences.pdf", "tours.txt", "Yara",
            "L1 | kayaking | licensed | Yara", "T8 | sunrise | accepted | Yara") with { Independent = false },
        Case.Fixture("granary",
            "How many tonnes of inspected barley do the two granaries hold in total? Give a number or " +
            "unknown if either amount is missing.",
            "hill.txt", "river.pdf", "unknown",
            "H4 | barley | inspected | 72", "G7 | barley | inspected | not recorded"),
        Case.Fixture("aquarium",
            "Divide the available litres of seawater equally among the active tanks. How many litres " +
            "per tank? Give a whole number.",
            "water.xlsx", "inventory.txt", "68",
            "W4 | seawater | available | 1156", "I4 | tanks | active | 17",
            ArithmeticOperation.Divide),
        Case.Fixture("ribbon",
            "Subtract one sash length from the available ribbon length, then divide the remainder by " +
            "the same sash length. Use the calculator twice. Give an integer.",
            "supplies.pdf", "patterns.xlsx", "26",
            "S2 | ribbon | available | 999", "P8 | sash | length | 37",
            ArithmeticOperation.Subtract) with { FinalOperation = ArithmeticOperation.Divide, Independent = false },
        Case.Fixture("auditorium",
            "Two seating plans have equal authority. Give the assigned section for group K if they " +
            "agree or ambiguous if they conflict.",
            "booking.xlsx", "usher.pdf", "ambiguous",
            "B9 | group K | assigned | Ridge", "U4 | group K | assigned | Lake"),
        Case.Fixture("fellowship",
            "Which applicant was nominated for sculpture and shortlisted for the winter residency? Give " +
            "the applicant name.",
            "nominees.xlsx", "residencies.xlsx", "Mei",
            "N7 | sculpture | nominated | Mei", "R2 | winter | shortlisted | Mei"),
        Case.Fixture("printing",
            "What is the total cost in cents of the delivered posters at the contracted price per " +
            "poster? Give an integer.",
            "delivery.txt", "rates.pdf", "5016",
            "D6 | posters | delivered | 132", "C4 | posters | contracted | 38",
            ArithmeticOperation.Multiply) with { Independent = false },
        Case.Fixture("station",
            "Does the scheduled platform for train D match the announced platform for train D? Give " +
            "yes, no or unknown if a platform is missing.",
            "schedule.pdf", "announcements.pdf", "unknown",
            "S4 | train D | scheduled | unavailable", "A7 | train D | announced | 8"),
        Case.Fixture("vials",
            "Add one full tray of amber vials to the loose amber vials, then divide the sum by the " +
            "amber tray capacity. Use the calculator for each operation. Give a whole number.",
            "counts.xlsx", "trays.txt", "18",
            "V7 | amber | loose | 782", "T7 | amber | capacity | 46",
            ArithmeticOperation.Add) with { FinalOperation = ArithmeticOperation.Divide },
        Case.Fixture("soundcheck",
            "Is the recorded pitch for bell P the same as the target pitch for bell P? Give yes or no.",
            "readings.txt", "targets.xlsx", "yes",
            "M1 | bell P | recorded | 440", "T5 | bell P | target | 440") with { Independent = false },
        Case.Fixture("patron",
            "Two equally binding notices list the confirmed sponsor of prize V. Return the sponsor if " +
            "they agree or ambiguous if they disagree.",
            "notice.pdf", "charter.txt", "ambiguous",
            "P4 | prize V | confirmed | Juniper", "C3 | prize V | confirmed | Willow")
    ];
}
