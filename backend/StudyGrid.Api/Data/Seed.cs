using Microsoft.EntityFrameworkCore;

namespace StudyGrid.Api.Data;

public static class Seed
{
    public static async Task RunAsync(AppDb db)
    {
        if (await db.Boards.AnyAsync()) return;

        var board = new Board
        {
            Title = "Sample: Earth & Space Science",
            Subject = "Science",
            OwnerSub = "system",
            OwnerName = "Study Grid",
            IsShared = true,
        };
        board.SetContent(new BoardContent
        {
            Categories =
            [
                Cat("The Solar System",
                    ("This planet is closest to the Sun.", "Mercury"),
                    ("The largest planet in our solar system.", "Jupiter"),
                    ("This planet is famous for its bright ring system.", "Saturn"),
                    ("Known as the Red Planet.", "Mars"),
                    ("The boundary region where the Sun's solar wind meets interstellar space.", "Heliopause")),
                Cat("Rocks & Minerals",
                    ("Rock formed from cooled magma or lava.", "Igneous rock"),
                    ("Rock formed from layers of compressed sediment.", "Sedimentary rock"),
                    ("Rock changed by heat and pressure.", "Metamorphic rock"),
                    ("The scale used to rank mineral hardness.", "Mohs scale"),
                    ("The hardest naturally occurring mineral.", "Diamond")),
                Cat("Weather",
                    ("Water falling from clouds as rain, snow, sleet, or hail.", "Precipitation"),
                    ("The instrument used to measure air pressure.", "Barometer"),
                    ("The layer of the atmosphere where weather happens.", "Troposphere"),
                    ("A boundary between two air masses.", "Front"),
                    ("The deflection of winds caused by Earth's rotation.", "Coriolis effect")),
                Cat("Earth's Layers",
                    ("The thin outermost layer of Earth.", "Crust"),
                    ("The thickest layer of Earth.", "Mantle"),
                    ("Earth's solid center, made mostly of iron and nickel.", "Inner core"),
                    ("Large moving pieces of Earth's lithosphere.", "Tectonic plates"),
                    ("The scientist who proposed continental drift.", "Alfred Wegener")),
                Cat("The Moon",
                    ("The Moon phase when it is fully lit from Earth's view.", "Full moon"),
                    ("The pull of the Moon's gravity causes these daily rises and falls of the ocean.", "Tides"),
                    ("When Earth's shadow falls on the Moon.", "Lunar eclipse"),
                    ("About how many days it takes the Moon to orbit Earth.", "About 27 days (27.3)"),
                    ("The first person to walk on the Moon.", "Neil Armstrong")),
            ]
        });
        db.Boards.Add(board);
        await db.SaveChangesAsync();
    }

    private static Category Cat(string name, params (string prompt, string answer)[] clues) => new()
    {
        Name = name,
        Clues = clues.Select((c, i) => new Clue { Points = (i + 1) * 100, Prompt = c.prompt, Answer = c.answer }).ToList(),
    };
}
