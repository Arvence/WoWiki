import type { Item } from '../models/item.model'

export const CLASSIC_ERA_ITEMS: readonly Item[] = [
  {
    id: 'classic-era-item-2042', name: 'Staff of Westfall', quality: 'rare', type: 'Two-Hand Staff', itemLevel: 24, requiredLevel: 0,
    source: 'A reward option for The Defias Brotherhood', description: 'A staff that grants Intellect and Spirit.',
    acquisition: { kind: 'quest-reward', questId: 'classic-era-quest-166' },
    provenance: { edition: 'classic-era', itemId: 2042, sourceUrl: 'https://www.wowhead.com/classic/item=2042/staff-of-westfall' },
  },
  {
    id: 'classic-era-item-5191', name: 'Cruel Barb', quality: 'rare', type: 'One-Hand Sword', itemLevel: 24, requiredLevel: 19,
    source: 'Dropped by Edwin VanCleef in The Deadmines', description: 'A sword that grants attack power.',
    acquisition: { kind: 'boss-drop', dungeon: 'The Deadmines', boss: 'Edwin VanCleef' },
    provenance: { edition: 'classic-era', itemId: 5191, sourceUrl: 'https://www.wowhead.com/classic/item=5191/cruel-barb' },
  },
  {
    id: 'classic-era-item-3491', name: 'Heavy Bronze Mace', quality: 'uncommon', type: 'One-Hand Mace', itemLevel: 25, requiredLevel: 20,
    source: 'Crafted with Blacksmithing (130)', description: 'A bronze mace that grants Strength.',
    acquisition: { kind: 'crafting', recipeId: 3296, profession: 'Blacksmithing', skill: 130, materials: [
      { name: 'Bronze Bar', quantity: 8 }, { name: 'Strong Flux', quantity: 1 }, { name: 'Moss Agate', quantity: 1 },
      { name: 'Shadowgem', quantity: 1 }, { name: 'Coarse Grinding Stone', quantity: 2 }, { name: 'Medium Leather', quantity: 2 },
    ] },
    provenance: { edition: 'classic-era', itemId: 3491, sourceUrl: 'https://www.wowhead.com/classic/spell=3296/heavy-bronze-mace' },
  },
]
