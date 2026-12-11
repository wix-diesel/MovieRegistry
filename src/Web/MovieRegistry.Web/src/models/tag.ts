export type TagKind = 'Movie' | 'Person' | 'User'

export interface TagItem {
  id: number
  name: string
  kind: TagKind
  assignmentCount: number
}
