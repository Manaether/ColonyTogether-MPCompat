using System;
using System.Collections.Generic;
using Verse;

namespace MPCompat_VehicleInteriorFramework;

// These are recognition patterns from the two shipped definitions, never
// generation instructions. B is historical only. A moved shelf stays put.
internal static class LegacyLayouts
{
    internal static readonly (string Model, Layout Plan)[] All =
    {
        // 15c3e47
        Read("VVE_BangBus", ".....#/B...../.....C/..D..#"),
        Read("VVE_Bunsen", "#...#/B.#../D.#.C/#...#"),
        Read("VVE_Highwayman", "#...#/B..../..#.C/#D..#"),
        Read("VVE_Mule", "B...#/D...C/....#"),
        Read("VVE_Prowler", "#..#/B..C/#D.#"),
        Read("VVE_Roadkill", "#..#/B.../D.#C/#..#"),
        Read("VVE_Scytheman", "##..##/B...#./D....C/##..##"),
        Read("VVE_Toad", "#...#/B..../....C/...../#.D.#"),
        Read("VVE_Traveller", "#..#/B..C/.D.#"),
        Read("VVE_Bulldog", "#....#/B.##../D.##.C/.....#"),
        Read("VVE_Mosquito", "##..#/#..../B...C/#D..#"),
        Read("VVE_Roadrunner", "B..#../...#../D....C/...#.#"),
        Read("VVE_Smuggler", "##....#/B.....C/#.D...#"),
        Read("VVE_Snatcher", "......#/B....../......C/....D.#"),
        Read("VVE_Tango", "#....#/B.#.../D....C/#....#"),
        Read("VVE_Trawler", ".....##/......#/B....../D.....C/......./......#/.....##"),
        Read("VVE_Wagon", "....#/B...C/..D.#"),
        Read("VVE_Wisent", ".....##/B...#../D.....C/....#../.....##"),
        Read("VVE_Badger", "#....#/B..#../D..#.C/#....#"),
        Read("VVE_BigRig", "....###/B...#../D.....C/....#../....###"),
        Read("VVE_Burya", "#...###/B..##../D.....C/#..##../#...###"),
        Read("VVE_Cherokee", "#........##/B.........#/D.........C/..........#/#........##"),
        Read("VVE_Goliath", "##...##/#.....#/B..#.../..###.C/...#.../#.....#/##.D.##"),
        Read("VVE_Hermano", "....###/B....../D.....C/....#.#/....###"),
        Read("VVE_Lightning", "#..##/B...C/#D..#"),
        Read("VVE_Louie", "###...#/#....../B.....C/#.....#/###D..#"),
        Read("VVE_Marshal", "......#/B.##.../D.##..C/....#.#/......#"),
        Read("VVE_Nomad", "....#/B..../....C/#.D.#"),
        Read("VVE_Paladin", "#.....#/B..#.../D.....C/#.....#"),
        Read("VVE_Springbok", "#...#/B...C/.D..#"),
        Read("VVE_Udar", "#...#/B.#../D.#.C/..#../#...#"),
        Read("RVwithPD", "........###/........#../B........../..........C/.........../........#../......D.###"),
        // 4e92c36
        Read("VVE_Mule", "...#../B..#../D....C/...#.."),
        Read("VVE_Scytheman", "....#../B...#../D.....C/....#.."),
        Read("VVE_Roadrunner", "B...#../....#../D.....C/....#../....#.."),
        Read("VVE_Trawler", "....#../....#../B...#../D.....C/....#../....#../....#.."),
        Read("VVE_Wisent", ".....#../.....#../B....#../D......C/.....#../.....#.."),
        Read("VVE_BigRig", "........#.../........#.../........#.../B.......#.../D..........C/........#.../........#.../........#..."),
        Read("VVE_Burya", ".....#.../.....#.../B....#.../D.......C/.....#.../.....#..."),
        Read("VVE_Cherokee", "..........#.../..........#.../..........#.../B.........#.../D............C/..........#.../..........#.../..........#..."),
        Read("VVE_Goliath", "........./........./........./........./B...C..../........./........./........./....D...."),
        Read("VVE_Hermano", "......#.../......#.../B.....#.../D........C/......#.../......#.../......#..."),
        Read("RVwithPD", "........#../........#../B.......#../..........C/........#../........#../......D.#.."),
    };

    private static (string, Layout) Read(string model, string rows) =>
        Layout.TryParse(rows.Split('/'), out var plan) ? (model, plan) :
            throw new InvalidOperationException("Invalid legacy vehicle layout " + model);

    internal static Layout Match(string model, IntVec3 size, IntVec3 door, IntVec3 cab, HashSet<IntVec3> walls)
    {
        foreach (var (key, plan) in All)
            if (model == key && plan.Width + 2 == size.x && plan.Height + 2 == size.z &&
                door == plan.Door && cab == plan.Cab && walls.SetEquals(plan.Walls))
                return plan;
        return null;
    }
}
