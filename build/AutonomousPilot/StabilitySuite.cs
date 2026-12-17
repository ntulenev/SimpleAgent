using SimpleAgent.Models.Tools;

namespace AutonomousPilot;

/// <summary>Measures routing stability on repeatable cases such as matching certifications to assignments.</summary>
internal static class StabilitySuite
{
    internal static readonly Case[] Cases =
    [
        Case.Fixture("stewards",
            "Which steward is certified for first aid and assigned to the balcony? Give the steward " +
            "name.",
            "certs.xlsx", "posts.pdf", "Anya",
            "S6 | first aid | certified | Anya", "T4 | balcony | assigned | Anya"),
        Case.Fixture("costumes",
            "How many rented jackets remain after deducting the returned jackets? Give an integer.",
            "rentals.pdf", "receipts.txt", "137",
            "R3 | jackets | rented | 218", "C3 | jackets | returned | 81",
            ArithmeticOperation.Subtract) with { Independent = false },
        Case.Fixture("berth",
            "Two equally authoritative logs specify a berth for vessel U. Give the assigned berth if " +
            "they agree or ambiguous if they conflict.",
            "harbour.txt", "mooring.xlsx", "ambiguous",
            "H5 | vessel U | assigned | Dune", "M4 | vessel U | assigned | Reef"),
        Case.Fixture("postage",
            "Find the total charge in cents for the mailed postcards at the agreed price per postcard. " +
            "Give a whole number.",
            "volume.xlsx", "fees.pdf", "2548",
            "P7 | postcards | mailed | 91", "F1 | postcards | agreed | 28",
            ArithmeticOperation.Multiply),
        Case.Fixture("lantern",
            "Does the tested colour of lantern Z match the specified colour of lantern Z? Give yes or " +
            "no.",
            "inspection.txt", "spec.xlsx", "yes",
            "I2 | lantern Z | tested | teal", "L7 | lantern Z | specified | teal") with { Independent = false },
        Case.Fixture("reserves",
            "What is the combined volume of stored water in the two valley reservoirs? Give a number or " +
            "unknown if either volume is missing.",
            "upper.pdf", "lower.pdf", "unknown",
            "U7 | valley | stored | 456", "D1 | valley | stored | unavailable"),
        Case.Fixture("canvas",
            "Subtract one panel width from the available canvas width, then divide the remainder by the " +
            "same panel width. Use the calculator twice. Give an integer.",
            "fabric.pdf", "dimensions.xlsx", "22",
            "F3 | canvas | available | 644", "B4 | panel | width | 28",
            ArithmeticOperation.Subtract) with { FinalOperation = ArithmeticOperation.Divide },
        Case.Fixture("workshop",
            "Which tutor teaches ceramics and has confirmed the evening shift? Give the tutor name.",
            "staff.txt", "rota.pdf", "Rosa",
            "A4 | ceramics | teaches | Rosa", "W9 | evening | confirmed | Rosa") with { Independent = false },
        Case.Fixture("locker",
            "Does the registered code for locker S match the observed code for locker S? Give yes, no " +
            "or unknown if a code is missing.",
            "register.xlsx", "audit.txt", "unknown",
            "K1 | locker S | registered | not provided", "N3 | locker S | observed | 559"),
        Case.Fixture("edition",
            "Is the delivered edition of manual B the same as the ordered edition of manual B? Give yes " +
            "or no.",
            "packing.pdf", "order.txt", "no",
            "Q3 | manual B | delivered | Maple", "O6 | manual B | ordered | Cedar"),
        Case.Fixture("tiles",
            "Add one full carton of cobalt tiles to the loose cobalt tiles, then divide the sum by the " +
            "cobalt carton capacity. Use the calculator for each operation. Give an integer.",
            "stock.txt", "cartons.xlsx", "14",
            "B8 | cobalt | loose | 429", "Z2 | cobalt | capacity | 33",
            ArithmeticOperation.Add) with { FinalOperation = ArithmeticOperation.Divide, Independent = false },
        Case.Fixture("curator",
            "Two notices of equal authority list the appointed curator for room Y. Give the curator if " +
            "they agree or ambiguous if they disagree.",
            "notice.pdf", "minutes.pdf", "ambiguous",
            "A4 | room Y | appointed | Vera", "B2 | room Y | appointed | Mika")
    ];
}
