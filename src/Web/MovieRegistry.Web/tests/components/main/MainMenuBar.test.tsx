import React from 'react'
import { fireEvent, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, useNavigate } from 'react-router-dom'
import { expect, it } from 'vitest'
import { MainMenuBar } from '../../../src/components/main/MainMenuBar'

const HistoryControls = () => {
  const navigate = useNavigate()

  return (
    <>
      <button type="button" onClick={() => void navigate(-1)}>履歴を戻る</button>
      <button type="button" onClick={() => void navigate(1)}>履歴を進む</button>
    </>
  )
}

it('同じ画面で履歴を移動するとパネルを閉じ、検索欄の入力は維持する', async () => {
  render(
    <MemoryRouter initialEntries={['/movies', '/movies?q=before']}>
      <MainMenuBar activeKey="movies" accountName={null} onLogout={async () => {}} />
      <HistoryControls />
    </MemoryRouter>,
  )

  const user = userEvent.setup()
  const search = screen.getByRole('searchbox', { name: '映画を検索' })
  const account = screen.getByRole('button', { name: 'アカウント', exact: true })
  await user.type(search, '作品名')
  await user.click(account)
  expect(account).toHaveAttribute('aria-expanded', 'true')

  // ポインターやフォーカスの移動を伴わず、履歴の変更だけを発生させる。
  fireEvent.click(screen.getByRole('button', { name: '履歴を戻る' }))
  await waitFor(() => expect(account).toHaveAttribute('aria-expanded', 'false'))
  expect(search).toHaveValue('作品名')

  fireEvent.click(screen.getByRole('button', { name: '履歴を進む' }))
  expect(account).toHaveAttribute('aria-expanded', 'false')
})
