import type { OwnershipIdSource, OwnershipImportItem } from '../models/ownershipImport'

/** 混在入力では接頭辞を必須とし、数字から種別を推測しない。 */
export const parseOwnershipIds = (text: string, source: OwnershipIdSource): OwnershipImportItem[] =>
  text.split(/[,\r\n]/).map(value => value.trim()).filter(Boolean).map((value, inputIndex) => {
    if (source !== 'Mixed') return { inputIndex, source, id: value }
    const match = /^(registry|tmdb|imdb)\s*:\s*(.*)$/i.exec(value)
    return { inputIndex, source: match?.[1] ?? '', id: match?.[2] ?? value }
  })
