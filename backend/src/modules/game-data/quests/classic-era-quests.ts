import type { Quest } from './quest.model'

export const CLASSIC_ERA_QUESTS: readonly Quest[] = [
  {
    id: 'classic-era-quest-200', name: 'Bookie Herod', zone: 'Stranglethorn Vale', faction: 'Alliance', level: 35, requiredLevel: 30,
    giver: 'Lieutenant Doren', objective: 'Retrieve the records upstairs in the two-story building at Kurzen’s Compound.',
    prerequisite: 'Jungle Secrets', rewardOptions: [],
    provenance: { edition: 'classic-era', questId: 200, sourceUrl: 'https://www.wowhead.com/classic/quest=200/bookie-herod' },
  },
  {
    id: 'classic-era-quest-1459', name: 'Reagents for Reclaimers Inc.', zone: 'Desolace', faction: 'Alliance', level: 35, requiredLevel: 30,
    giver: 'Kreldig Ungor', objective: 'Collect seven Scorpashi Venom and three Aged Kodo Hides for Kreldig Ungor.',
    prerequisite: 'The earlier level 33 Reagents for Reclaimers Inc. quest', rewardOptions: [],
    provenance: { edition: 'classic-era', questId: 1459, sourceUrl: 'https://pullcall.com/classic/db/quest/1459-reagents-for-reclaimers-inc' },
  },
  {
    id: 'classic-era-quest-581', name: 'Hunt for Yenniku', zone: 'Stranglethorn Vale', faction: 'Horde', level: 34, requiredLevel: 30,
    giver: 'Nimboya', objective: 'Collect nine Bloodscalp Tusks and return to Grom’gol Base Camp.', rewardOptions: [],
    provenance: { edition: 'classic-era', questId: 581, sourceUrl: 'https://www.wowhead.com/classic/quest=581/hunt-for-yenniku' },
  },
  {
    id: 'classic-era-quest-1365', name: "Khan Dez'hepah", zone: 'Desolace', faction: 'Horde', level: 35, requiredLevel: 30,
    giver: 'Felgur Twocuts', objective: 'Defeat the Kolkar leader and return with his head.', rewardOptions: [],
    provenance: { edition: 'classic-era', questId: 1365, sourceUrl: 'https://www.wowhead.com/classic/quest=1365/khan-dezhepah' },
  },
  {
    id: 'classic-era-quest-187', name: 'Tiger Mastery', zone: 'Stranglethorn Vale', faction: 'Both', level: 35, requiredLevel: 28,
    giver: 'Ajeck Rouack', objective: 'Slay ten Elder Stranglethorn Tigers.', prerequisite: 'The previous Tiger Mastery quest (186)', rewardOptions: [],
    provenance: { edition: 'classic-era', questId: 187, sourceUrl: 'https://www.wowhead.com/classic/quest=187/tiger-mastery' },
  },
  {
    id: 'classic-era-quest-166', name: 'The Defias Brotherhood', zone: 'Westfall', faction: 'Alliance', level: 22, requiredLevel: 14,
    giver: 'Gryan Stoutmantle', objective: 'Defeat Edwin VanCleef in The Deadmines and return with his head.',
    dungeon: 'The Deadmines',
    prerequisite: 'The preceding steps of The Defias Brotherhood chain',
    rewardOptions: [{ name: 'Staff of Westfall', itemId: 'classic-era-item-2042' }, { name: 'Chausses of Westfall' }, { name: 'Tunic of Westfall' }],
    provenance: { edition: 'classic-era', questId: 166, sourceUrl: 'https://www.wowhead.com/classic/quest=166/the-defias-brotherhood' },
  },
]
