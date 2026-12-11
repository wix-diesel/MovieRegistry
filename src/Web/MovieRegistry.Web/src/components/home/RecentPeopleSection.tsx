import { Link } from 'react-router-dom'
import type { PersonSummary } from '../../models/person'
import { TileScroller } from '../common/TileScroller'
import { PersonCard } from '../main/PersonCard'

interface RecentPeopleSectionProps {
  people: PersonSummary[]
  loading: boolean
  error: string | null
}

export const RecentPeopleSection = ({ people, loading, error }: RecentPeopleSectionProps) => (
  <TileScroller
    items={people}
    renderItem={(person) => (
      <PersonCard
        name={person.name}
        subtitle={person.englishName || undefined}
        imageUrl={person.primaryImageUrl}
        linkTo={`/persons/${person.id}`}
      />
    )}
    getItemKey={(person) => person.id}
    title="最近追加された人物"
    headerAction={<Link className="theater-section-link" to="/people">人物一覧 <span aria-hidden="true">→</span></Link>}
    ariaLabelPrefix="最近追加された人物"
    emptyMessage="最近追加された人物はありません。"
    loadingMessage="最近追加された人物を読み込み中..."
    isLoading={loading}
    errorMessage={error}
    scrollContainerClassName="top-people-scroller"
  />
)
