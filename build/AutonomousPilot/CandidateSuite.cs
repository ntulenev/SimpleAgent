using SimpleAgent.Models.Tools;

namespace AutonomousPilot;

/// <summary>Exercises the first candidate on unseen cases such as matching growers to market stalls.</summary>
internal static class CandidateSuite
{
    internal static readonly Case[] Cases =
    [
        Case.Fixture("orchard",
            "Which grower has a certified plum harvest and a reserved stall in hall C? Give the grower " +
            "name.",
            "growers.xlsx", "market.pdf", "Enid",
            "A21 | plum | certified | Enid", "M7 | hall C | reserved | Enid"),
        Case.Fixture("gloves",
            "After deducting rejected winter gloves from delivered winter gloves, how many are left? " +
            "Give an integer.",
            "delivery.txt", "defects.xlsx", "137",
            "D3 | winter | delivered | 186", "N6 | winter | rejected | 49",
            ArithmeticOperation.Subtract) with { Independent = false },
        Case.Fixture("tram",
            "Two equally authoritative bulletins state the temporary terminus for line K. Give that " +
            "terminus if they agree or ambiguous if they differ.",
            "bulletin.pdf", "detour.txt", "ambiguous",
            "B7 | line K | temporary | Canal", "E4 | line K | temporary | Wharf"),
        Case.Fixture("pottery",
            "How many cents are due for all fired ochre bowls at the listed rate per ochre bowl? Give " +
            "an integer.",
            "kilns.pdf", "rates.xlsx", "1242",
            "L1 | ochre | fired | 46", "R8 | ochre | listed | 27",
            ArithmeticOperation.Multiply),
        Case.Fixture("signal",
            "Does the programmed signal for tower B match the required signal for tower B? Give yes or " +
            "no.",
            "settings.xlsx", "code.txt", "yes",
            "G4 | tower B | programmed | steady", "X3 | tower B | required | steady") with { Independent = false },
        Case.Fixture("wetland",
            "What is the combined observed count of herons at the two sites? Give the count or unknown " +
            "if either observation is missing.",
            "lagoon.pdf", "inlet.pdf", "unknown",
            "P2 | herons | observed | 23", "I3 | herons | observed | not recorded"),
        Case.Fixture("rope",
            "Subtract one standard coil length from the available lime rope, then divide the remainder " +
            "by the same coil length. Use the calculator twice. Give a whole number.",
            "inventory.xlsx", "coils.txt", "16",
            "S1 | lime | available | 408", "T8 | lime | standard | 24",
            ArithmeticOperation.Subtract) with { FinalOperation = ArithmeticOperation.Divide },
        Case.Fixture("recital",
            "Which performer passed the cello audition and accepted a matinee invitation? Return the " +
            "name.",
            "auditions.pdf", "invites.xlsx", "Vera",
            "A5 | cello | passed | Vera", "K8 | matinee | accepted | Vera") with { Independent = false },
        Case.Fixture("tapestry",
            "Does the registered dye for fabric X match its tested dye? Give yes, no or unknown if a " +
            "dye is unavailable.",
            "registry.txt", "lab.xlsx", "unknown",
            "F2 | fabric X | registered | unavailable", "Q9 | fabric X | tested | ochre"),
        Case.Fixture("tunnel",
            "Is the installed lining for section D the same as the specified lining for section D? Give " +
            "yes or no.",
            "works.txt", "spec.pdf", "no",
            "W2 | section D | installed | clay", "V7 | section D | specified | stone"),
        Case.Fixture("mosaic",
            "Add a full carton of jade tiles to the loose jade tiles, then divide the sum by the jade " +
            "carton size. Use the calculator for each operation. Give an integer.",
            "tiles.xlsx", "sizes.pdf", "18",
            "C3 | jade | loose | 272", "H6 | jade | carton | 16",
            ArithmeticOperation.Add) with { FinalOperation = ArithmeticOperation.Divide, Independent = false },
        Case.Fixture("costume",
            "Both costume sheets have equal authority. Give the assigned colour for the soloist if the " +
            "sheets agree or ambiguous if they conflict.",
            "wardrobe.txt", "director.xlsx", "ambiguous",
            "U8 | soloist | assigned | amber", "S1 | soloist | assigned | gold")
    ];
}
