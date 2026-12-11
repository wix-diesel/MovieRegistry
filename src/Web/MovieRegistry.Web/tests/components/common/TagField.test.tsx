import React from 'react'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { TagField, MAX_TAG_SUGGESTIONS, type TagChip } from '../../../src/components/common/TagField'

const chips: TagChip[] = [{ key: 'action', label: 'Action' }]
const suggestions: TagChip[] = [
  { key: 'drama', label: 'Drama' },
  { key: 'comedy', label: 'Comedy' },
]

describe('TagField', () => {
  it('付与済みのチップを表示する', () => {
    render(
      <TagField
        id="tag-field-test"
        label="Tag"
        chips={chips}
        inputValue=""
        placeholder="Add tag..."
        suggestions={[]}
        onInputChange={vi.fn()}
        onSelectSuggestion={vi.fn()}
        onRemoveChip={vi.fn()}
      />,
    )

    expect(screen.getByText('Action')).toBeInTheDocument()
  })

  it('入力すると onInputChange が呼ばれ、候補が表示される', async () => {
    const user = userEvent.setup()
    const onInputChange = vi.fn()

    render(
      <TagField
        id="tag-field-test"
        label="Tag"
        chips={[]}
        inputValue="dr"
        placeholder="Add tag..."
        suggestions={suggestions}
        onInputChange={onInputChange}
        onSelectSuggestion={vi.fn()}
        onRemoveChip={vi.fn()}
      />,
    )

    expect(screen.getByText('Drama')).toBeInTheDocument()
    expect(screen.getByText('Comedy')).toBeInTheDocument()

    await user.type(screen.getByLabelText('Tag'), 'a')
    expect(onInputChange).toHaveBeenCalled()
  })

  it('候補を選択すると onSelectSuggestion が呼ばれる', async () => {
    const user = userEvent.setup()
    const onSelectSuggestion = vi.fn()

    render(
      <TagField
        id="tag-field-test"
        label="Tag"
        chips={[]}
        inputValue="dr"
        placeholder="Add tag..."
        suggestions={suggestions}
        onInputChange={vi.fn()}
        onSelectSuggestion={onSelectSuggestion}
        onRemoveChip={vi.fn()}
      />,
    )

    await user.click(screen.getByText('Drama'))
    expect(onSelectSuggestion).toHaveBeenCalledWith('drama')
  })

  it('チップの削除ボタンで onRemoveChip が呼ばれる', async () => {
    const user = userEvent.setup()
    const onRemoveChip = vi.fn()

    render(
      <TagField
        id="tag-field-test"
        label="Tag"
        chips={chips}
        inputValue=""
        placeholder="Add tag..."
        suggestions={[]}
        onInputChange={vi.fn()}
        onSelectSuggestion={vi.fn()}
        onRemoveChip={onRemoveChip}
      />,
    )

    await user.click(screen.getByLabelText('Action を削除'))
    expect(onRemoveChip).toHaveBeenCalledWith('action')
  })

  it('候補上限は 8 件である', () => {
    expect(MAX_TAG_SUGGESTIONS).toBe(8)
  })

  it('onCommitFreeText 未指定時は Enter を押してもフリーテキストが確定しない', async () => {
    const user = userEvent.setup()
    const onInputChange = vi.fn()

    render(
      <TagField
        id="tag-field-test"
        label="Tag"
        chips={[]}
        inputValue="custom"
        placeholder="Add tag..."
        suggestions={[]}
        onInputChange={onInputChange}
        onSelectSuggestion={vi.fn()}
        onRemoveChip={vi.fn()}
      />,
    )

    const input = screen.getByLabelText('Tag')
    await user.click(input)
    await user.keyboard('{Enter}')

    // onCommitFreeText が渡されていないため、確定に相当する呼び出しは発生しない
    // （Enter キー自体は onInputChange を発火させない）
    expect(onInputChange).not.toHaveBeenCalled()
  })

  it('onCommitFreeText 指定時は Enter で呼ばれる', async () => {
    const user = userEvent.setup()
    const onCommitFreeText = vi.fn()

    render(
      <TagField
        id="tag-field-test"
        label="Tag"
        chips={[]}
        inputValue="custom"
        placeholder="Add tag..."
        suggestions={[]}
        onInputChange={vi.fn()}
        onSelectSuggestion={vi.fn()}
        onRemoveChip={vi.fn()}
        onCommitFreeText={onCommitFreeText}
      />,
    )

    const input = screen.getByLabelText('Tag')
    await user.click(input)
    await user.keyboard('{Enter}')

    expect(onCommitFreeText).toHaveBeenCalledTimes(1)
  })
})
