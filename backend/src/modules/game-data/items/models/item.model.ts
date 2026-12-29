export const ITEM_QUALITIES = ['poor', 'common', 'uncommon', 'rare', 'epic', 'legendary'] as const
export type ItemQuality = (typeof ITEM_QUALITIES)[number]
export type ItemAcquisition =
  | { kind: 'quest-reward'; questId: string }
  | { kind: 'boss-drop'; dungeon: string; boss: string }
  | { kind: 'crafting'; recipeId: number; profession: string; skill: number; materials: { name: string; quantity: number }[] }

export class Item {
  id!: string
  name!: string
  quality!: ItemQuality
  type!: string
  itemLevel!: number
  requiredLevel!: number
  source!: string
  description!: string
  acquisition?: ItemAcquisition
  provenance?: { edition: 'classic-era'; itemId: number; sourceUrl: string }
}
