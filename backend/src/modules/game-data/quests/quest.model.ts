export type QuestFaction = 'Alliance' | 'Horde' | 'Both'

export type Quest = {
  id: string
  name: string
  zone: string
  faction: QuestFaction
  level: number
  requiredLevel: number
  giver: string
  objective: string
  dungeon?: string
  prerequisite?: string
  rewardOptions: { name: string; itemId?: string }[]
  provenance: { edition: 'classic-era'; questId: number; sourceUrl: string }
}
