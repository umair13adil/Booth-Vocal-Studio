namespace Booth.Core.Music;

/// Common English words the rules in Syllables get wrong, grouped by how many syllables they have.
/// Made by checking the rules against the CMU Pronouncing Dictionary (Carnegie Mellon University, BSD licence)
/// for the 12,000 most used English words.
static class EnglishSyllables
{
    static readonly (int Count, string Words)[] Lists =
    [
        (1, """
            belle clothes drawer george hughes isle jacques league leagues mosque plague plaque rogue styles tongue vague vogue
            """),
        (2, """
            acne acres ahmed alfred antique averaged awesome baseball baseline beaten belgium berkeley beyond billion billions
            bracelet brilliant bryan bryant business buyer buyers c'mon cafe carriage catholic catholics centres chaos cheated
            chile chloe chocolate choir cleveland client clients coleman colleague colleagues colonel comeback critique diamond
            diamonds dj eaten elsewhere evening every facebook farewell fashion fashioned fatigue fired fireworks fluid fluids flyers
            forecast forehead foremost framework fuels gameplay gateway genius genres georgia giant giants greater greatest
            guidelines hatred haven't headaches heated hired homeland homemade hometown homework household households hundred
            iceland jared jesse joel joey jose judgement julia julius junior largely layer layers layout leicester leo leonard
            lifelong lifestyle lifetime likewise limestone livestock louis louise loyal luis lyon marriage maya maybe mayo mayor
            mccain metres meyer michelle milestone million millions minecraft monte myers naive naked nashville nike nineteenth
            ninety noah notebook ok o'clock o'neill onion onions opera people people's peoples pierre pipeline player players playoff
            playoffs poem poems poet poets princeton react rhythm royal royals ruin ruined ruins ryan sacred safety savior science
            seated senior seniors shakespeare sidewalk someday somehow sometime somewhat sophomore sovereign spacecraft spokesman
            strangely surgeon surgeons sweater technique techniques theo theorem thereby therefore thereof threaten threatened
            threatens timeline tire tired tires torres trademark treated trillion tumblr tv union unions unique voyage warehouse
            wednesday whereby wholesale wicked widespread william williams xbox yuan zoe
            """),
        (3, """
            acquire acquired admired advancement albeit alien aliens andrea angeles anime announcement announcements anyone
            anyone's area areas arrangement arrangements audience australia australia's australian averaging barrier barriers
            basically battalion behavior behaviors behaviour betrayal billionaire brazilian businesses businessman
            carrier carriers catalogue cereal chaotic civilian civilians companion companions courier creating creation creative
            creator creators croatia decorative defeated desire desired desires dialogue diego dominion earlier earliest easier
            easiest element elements empire employee employees employer employers endorsement enforcement entire everyday
            everything everytime everywhere familiar finale gabriel garcia genuine happier hawaii healthier heavier heroic heroin
            idea ideas imagery influence influenced infrared inspired intriguing involvement italian joshua kardashian libya
            likelihood linear loyalty marriages mccarthy mcdonald mcdonald's mercedes millionaire mohammed montgomery montreal
            moreover museum museums nonetheless nuclear nutrients o'brien opinion opinions parliament peculiar pneumonia poetic
            poetry policeman rafael ratio reaction reactions reactor realise realised realize realized rebellion recipe recipes
            reinforce reinforced repeated romeo royalty ruining sciences scientist seattle shareholders sierra solely sovereignty
            stereo suicide supplier suppliers takeover taxpayer taxpayers theatre threatening tokyo toyota tuition vegetable
            vegetables video vienna virginia visually whoever wyoming zimbabwe
            """),
        (4, """
            algorithm algorithms aluminium appreciate arguably associate associates audiences behavioral california caribbean
            coalition coincidence constituents coordinate coordinates criticisms dementia diabetes edinburgh emotionally enjoyable
            entirely european europeans everybody experience experienced february genetically genuinely influences influential
            ingredient ingredients initiate ironically january kilometres laboratories laboratory mechanisms negotiate organisms
            oriental oriented pennsylvania petroleum realism realistic realities reality realizes realizing recipient recipients
            recreation repeatedly retirement reunited sanctuary santiago scientific specifically spontaneous theatrical
            unreasonable veterinary whatsoever
            """),
        (5, """
            appreciated appreciation associated association associations automatically christianity constituency continuity
            cooperative coordinated coordination coordinator creativity economically enthusiasm enthusiastic experiences
            experiencing initiated judiciary louisiana minneapolis negotiated negotiating negotiation negotiations orientation
            parliamentary radioactive recreational sociology
            """),
        (6, """
            mediterranean simultaneously
            """),
    ];

    public static readonly Dictionary<string, int> Irregular = Lists
        .SelectMany(l => l.Words.Split((char[])[' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(w => (w, l.Count)))
        .ToDictionary(x => x.w, x => x.Count);
}
