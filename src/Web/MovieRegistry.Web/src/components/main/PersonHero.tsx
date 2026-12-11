import { ProcessingImage } from '../common/ProcessingImage'
import { Link } from 'react-router-dom'
import type { PersonDetail } from '../../models/personDetail'
import { handleImageError, NO_IMAGE_SRC } from '../../constants/image'
import { ExternalLinkList } from './ExternalLinkList'

interface PersonHeroProps {
  person: PersonDetail
  roleLabel: string
  canEdit: boolean
}

const formatDate = (value: string | null): string => {
  if (!value) {
    return '-'
  }

  const date = new Date(value)
  if (Number.isNaN(date.getTime())) {
    return value
  }

  return date.toLocaleDateString('ja-JP', {
    year: 'numeric',
    month: 'long',
    day: 'numeric',
  })
}

const formatGender = (value: string | null): string => {
  if (!value) {
    return '不明'
  }

  const normalized = value.toLowerCase()
  if (normalized === 'male') {
    return '男性'
  }

  if (normalized === 'female') {
    return '女性'
  }

  if (normalized === 'other') {
    return 'その他'
  }

  return value
}

const fallbackText = (value: string, fallback: string): string =>
  value.trim().length > 0 ? value : fallback

export const PersonHero = ({ person, roleLabel, canEdit }: PersonHeroProps) => (
  <section className="theater-panel person-hero" aria-labelledby="person-title">
    <div className="catalog-tile-poster" title={person.primaryImageUrl ? undefined : '画像未登録'}>
      {person.primaryImageUrl || person.imageUrls.length > 0 ? (
        <ProcessingImage
          key={person.id}
          imageId={person.imageUrls[0]?.id ?? 0}
          processingStatus={person.imageUrls[0]?.processingStatus}
          processingError={person.imageUrls[0]?.processingError}
          src={person.primaryImageUrl ?? NO_IMAGE_SRC}
          alt={person.name}
          onError={handleImageError}
        />
      ) : (
        <span className="material-symbols-outlined" aria-hidden="true">person</span>
      )}
    </div>
    <div className="person-hero-details">
      <h1 id="person-title" className="theater-title">{person.name}</h1>
      {person.englishName && <p className="person-english-name">{person.englishName}</p>}
      <dl className="person-hero-meta">
        <div>
          <dt>役割</dt>
          <dd>{roleLabel}</dd>
        </div>
        <div>
          <dt>生年月日</dt>
          <dd>{formatDate(person.birthday)}</dd>
        </div>
        {person.deathDate && (
          <div>
            <dt>没年月日</dt>
            <dd>{formatDate(person.deathDate)}</dd>
          </div>
        )}
        <div>
          <dt>性別</dt>
          <dd>{formatGender(person.gender)}</dd>
        </div>
      </dl>
      <div className="person-hero-biography">
        <h2>プロフィール</h2>
        <p>{fallbackText(person.biography, '説明がありません。')}</p>
      </div>
      {(canEdit || person.tags.length > 0) && (
        <div className="person-hero-actions">
          {canEdit && (
            <Link className="theater-button" to={`/persons/${person.id}/edit`}>
              <span className="material-symbols-outlined" aria-hidden="true">edit</span>
              人物を編集
            </Link>
          )}
          {person.tags.map((tag) => (
            <Link key={tag.id} to={`/tags/${tag.id}/persons`} className="theater-button">
              {tag.name}
            </Link>
          ))}
        </div>
      )}
      <ExternalLinkList links={person.externalLinks} />
    </div>
  </section>
)
