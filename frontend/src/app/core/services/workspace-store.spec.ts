import { vi } from 'vitest';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { API_URL } from '../api';
import { WorkspaceStore } from './workspace-store';

const detail = (over = {}) => ({
  id: 1,
  title: 'Kickoff',
  meetingDate: '2026-12-01',
  transcript: 'Sam: I will send the deck.',
  summary: 'Short summary',
  decisions: ['Ship it'],
  analysisStatus: 'done',
  analysisError: null,
  actions: [
    {
      id: 7,
      meetingId: 1,
      description: 'Send deck',
      owner: 'Sam',
      dueDate: null,
      status: 'todo',
      needsReview: true,
      sourceQuote: null,
    },
  ],
  ...over,
});

describe('WorkspaceStore', () => {
  let store: WorkspaceStore;
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    store = TestBed.inject(WorkspaceStore);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    store.reset();
    http.verify();
    vi.useRealTimers();
  });

  async function load(d = detail()) {
    const p = store.refresh();
    http.expectOne(`${API_URL}/meetings`).flush([{ id: d.id }]);
    await Promise.resolve();
    await Promise.resolve();
    http.expectOne(`${API_URL}/meetings/${d.id}`).flush(d);
    await p;
  }

  it('loads meetings and notes from the API', async () => {
    await load();
    expect(store.meetings().length).toBe(1);
    expect(store.notes('1').actions[0].owner).toBe('Sam');
    expect(store.loaded()).toBe(true);
  });

  it('shows the AI error message when analysis failed, and keeps the transcript', async () => {
    await load(
      detail({ analysisStatus: 'failed', analysisError: 'The AI is rate limited right now.' }),
    );
    expect(store.analysis()['1'].status).toBe('error');
    expect(store.meeting('1')?.transcript).toContain('send the deck');
  });

  it('completes an action optimistically and sends the update', async () => {
    await load();
    store.completeAction('1', '7', true);
    expect(store.notes('1').actions[0].completed).toBe(true);
    await Promise.resolve();
    const req = http.expectOne(`${API_URL}/actions/7`);
    expect(req.request.body.status).toBe('done');
    req.flush({});
  });

  it('reset clears everything (used on logout)', async () => {
    await load();
    store.reset();
    expect(store.meetings()).toEqual([]);
    expect(store.loaded()).toBe(false);
  });
  it('shows a saved meeting immediately while analysis is pending', async () => {
    const result = store.createMeeting('Kickoff', '2026-12-01', { text: 'Sam: hi' });
    http.expectOne(`${API_URL}/meetings`).flush(
      detail({
        analysisStatus: 'pending',
        summary: '',
        decisions: [],
        actions: [],
      }),
    );
    expect(await result).toBe('1');
    expect(store.meeting('1')?.title).toBe('Kickoff');
    expect(store.analysis()['1'].status).toBe('loading');
    expect(store.analysis()['1'].message).toContain('saved');
  });

  it('resumes watching a pending meeting after refreshing', async () => {
    await load(detail({ analysisStatus: 'processing' }));
    expect(store.analysis()['1'].status).toBe('loading');
  });

  it('ignores a create response arriving after logout', async () => {
    const result = store.createMeeting('Kickoff', '2026-12-01', { text: 'Sam: hi' });
    const req = http.expectOne(`${API_URL}/meetings`);
    store.reset();
    req.flush(detail());
    await expect(result).rejects.toThrow('session changed');
    expect(store.meetings()).toEqual([]);
  });

  it('queues a retry instead of waiting for the model', async () => {
    await load(detail({ analysisStatus: 'failed' }));
    const result = store.analyze('1');
    http.expectOne(`${API_URL}/meetings/1/analyze`).flush(detail({ analysisStatus: 'pending' }));
    await result;
    expect(store.analysis()['1'].status).toBe('loading');
  });

  it('polls until completion and then stops', async () => {
    vi.useFakeTimers();
    await load(detail({ analysisStatus: 'processing', summary: '', actions: [] }));
    vi.advanceTimersByTime(1000);
    http.expectOne(`${API_URL}/meetings/1`).flush(detail());
    expect(store.analysis()['1'].status).toBe('idle');
    expect(store.notes('1').summary).toBe('Short summary');
    vi.advanceTimersByTime(10000);
    http.expectNone(`${API_URL}/meetings/1`);
  });

  it('stops polling and offers retry if progress cannot be fetched', async () => {
    vi.useFakeTimers();
    await load(detail({ analysisStatus: 'processing' }));
    vi.advanceTimersByTime(1000);
    http.expectOne(`${API_URL}/meetings/1`).flush({}, { status: 503, statusText: 'Unavailable' });
    expect(store.analysis()['1'].status).toBe('error');
    expect(store.meeting('1')).toBeTruthy();
    vi.advanceTimersByTime(10000);
    http.expectNone(`${API_URL}/meetings/1`);
  });

  it('cancels an in-flight progress request when signing out', async () => {
    vi.useFakeTimers();
    await load(detail({ analysisStatus: 'processing' }));
    vi.advanceTimersByTime(1000);
    const req = http.expectOne(`${API_URL}/meetings/1`);
    store.reset();
    expect(req.cancelled).toBe(true);
    expect(store.meetings()).toEqual([]);
  });
  // Let the HTTP promise -> catch -> rollback chain settle without a real network.
  async function settle() {
    for (let i = 0; i < 8; i++) await Promise.resolve();
  }

  it('does not apply user A rollback data after user B signs in', async () => {
    await load();
    store.saveNotes('1', 'Edited by A', []);
    http.expectOne(`${API_URL}/meetings/1`).flush({}, { status: 500, statusText: 'Save failed' });
    await settle();
    const oldRollback = http.expectOne(`${API_URL}/meetings/1`);
    store.reset();
    await load(detail({ id: 2, title: 'B meeting', transcript: 'Private to B', actions: [] }));
    oldRollback.flush(detail({ title: 'A private meeting', transcript: 'Private to A' }));
    await settle();
    expect(store.meetings().map((m) => m.id)).toEqual(['2']);
    expect(store.meeting('1')).toBeUndefined();
    expect(store.notes('1').summary).toBe('');
    expect(store.analysis()['1']).toBeUndefined();
    expect(store.storageError()).toBe('');
  });

  it('does not dispatch a rollback when an old save fails after logout', async () => {
    await load();
    store.saveNotes('1', 'A edit', []);
    const oldSave = http.expectOne(`${API_URL}/meetings/1`);
    store.reset();
    store.storageError.set('New session message');
    oldSave.flush({}, { status: 500, statusText: 'Old failure' });
    await settle();
    http.expectNone(`${API_URL}/meetings/1`);
    expect(store.storageError()).toBe('New session message');
    expect(store.meetings()).toEqual([]);
  });

  it('does not clear the new session error when an old save succeeds', async () => {
    await load();
    store.saveNotes('1', 'A edit', []);
    const oldSave = http.expectOne(`${API_URL}/meetings/1`);
    store.reset();
    store.storageError.set('B save failed');
    oldSave.flush({});
    await settle();
    expect(store.storageError()).toBe('B save failed');
  });

  it('does not apply a failed old action creation to the new session', async () => {
    await load();
    store.addAction('1', { description: 'A task', owner: null, dueDate: null, status: 'todo' });
    const oldCreate = http.expectOne(`${API_URL}/meetings/1/actions`);
    store.reset();
    store.storageError.set('B message');
    oldCreate.flush({}, { status: 500, statusText: 'Old failure' });
    await settle();
    expect(store.storageError()).toBe('B message');
    expect(store.actions()).toEqual([]);
  });

  it('does not dispatch a deferred update after the originating session ends', async () => {
    await load();
    const draft = { description: 'A task', owner: null, dueDate: null, status: 'todo' as const };
    store.addAction('1', draft);
    const create = http.expectOne(`${API_URL}/meetings/1/actions`);
    const tempId = store.notes('1').actions.find((a) => a.id.startsWith('tmp-'))!.id;
    store.updateAction('1', tempId, { ...draft, description: 'Changed A task' });
    store.reset();
    create.flush({ ...detail().actions[0], id: 99 });
    await settle();
    http.expectNone(`${API_URL}/actions/99`);
    expect(store.notes('1').actions).toEqual([]);
    expect(store.storageError()).toBe('');
  });

  it('does not dispatch a deferred delete after the originating session ends', async () => {
    await load();
    store.addAction('1', { description: 'A task', owner: null, dueDate: null, status: 'todo' });
    const create = http.expectOne(`${API_URL}/meetings/1/actions`);
    const tempId = store.notes('1').actions.find((a) => a.id.startsWith('tmp-'))!.id;
    store.deleteAction('1', tempId);
    store.reset();
    create.flush({ ...detail().actions[0], id: 99 });
    await settle();
    http.expectNone(`${API_URL}/actions/99`);
    expect(store.notes('1').actions).toEqual([]);
  });

  it('does not fetch old meeting details if a list response arrives after logout', async () => {
    const refresh = store.refresh();
    const oldList = http.expectOne(`${API_URL}/meetings`);
    store.reset();
    oldList.flush([{ id: 1 }]);
    await refresh;
    http.expectNone(`${API_URL}/meetings/1`);
    expect(store.meetings()).toEqual([]);
    expect(store.loaded()).toBe(false);
  });
});
