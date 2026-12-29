import type { Character } from '../../characters/types/character'

export type DatabaseCategory = 'characters' | 'classes' | 'dungeons' | 'raids' | 'items' | 'quests'
export type GameClass = { id: string; name: string; roles: Array<'tank' | 'healer' | 'damage'>; resource: string; armor: string; description: string }
export type Dungeon = { id: string; name: string; location: string; levelRange: string; playerLimit: number; bosses: string[]; description: string }
export type Raid = { id: string; name: string; location: string; level: number; playerLimit: number; bosses: string[]; description: string }
export type ItemAcquisition = { kind: 'quest-reward'; questId: string }
  | { kind: 'boss-drop'; dungeon: string; boss: string }
  | { kind: 'crafting'; recipeId: number; profession: string; skill: number; materials: { name: string; quantity: number }[] }
export type Item = { id: string; name: string; quality: 'poor' | 'common' | 'uncommon' | 'rare' | 'epic' | 'legendary'; type: string; itemLevel: number; requiredLevel: number; source: string; description: string; acquisition?: ItemAcquisition; provenance?: { sourceUrl: string } }
export type Quest = { id: string; name: string; zone: string; faction: 'Alliance' | 'Horde' | 'Both'; level: number; requiredLevel: number; giver: string; objective: string; dungeon?: string; prerequisite?: string; rewardOptions: { name: string; itemId?: string }[]; provenance: { sourceUrl: string } }
export type DatabaseRecord = Character | GameClass | Dungeon | Raid | Item | Quest
export type DatabaseCollectionMap = { characters: Character; classes: GameClass; dungeons: Dungeon; raids: Raid; items: Item; quests: Quest }
