import { fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { expect, it, vi } from 'vitest'
import { requestRestore } from '@/shared/api/artifacts'
import { RestoreWizardDialog } from './RestoreWizardDialog'

vi.mock('@/shared/i18n', () => ({ getStoredLanguage: () => 'en', useI18n: () => ({ t: (s: string) => s }) }))
vi.mock('@/shared/api/agents', () => ({ getAgents: async () => [] }))
vi.mock('@/shared/api/artifacts', () => ({
  getRestoreDestination: async () => ({ source: '/srv/site', isLegacy: false, isDatabase: false }),
  requestRestore: vi.fn(async () => ({ restoreJobId: 'queued' })),
}))

it.each([true, false])('sends the confirmed destination and mode (dry run %s)', async (dryRun) => {
  vi.clearAllMocks()
  render(
    <QueryClientProvider client={new QueryClient()}>
      <RestoreWizardDialog
        open
        artifact={{ id: 'id', fileName: 'site.zip', size: 123, createdAt: '2026-01-01', jobId: 'job' }}
        onClose={vi.fn()}
      />
    </QueryClientProvider>,
  )
  fireEvent.click(screen.getByRole('button', { name: 'Next' }))
  const name = await screen.findByLabelText('File or folder name')
  expect(name).toHaveValue('')
  fireEvent.change(name, { target: { value: 'copy' } })
  if (dryRun) fireEvent.click(screen.getByRole('switch'))
  fireEvent.click(screen.getByRole('button', { name: 'Next' }))
  fireEvent.change(screen.getByRole('textbox'), { target: { value: 'site.zip' } })
  fireEvent.click(screen.getByRole('button', { name: dryRun ? 'Dry run' : 'Restore' }))
  await waitFor(() => expect(requestRestore).toHaveBeenCalledWith(expect.objectContaining({
    dryRun, expectedSource: '/srv/site', targetName: dryRun ? undefined : 'copy',
  })))
})
