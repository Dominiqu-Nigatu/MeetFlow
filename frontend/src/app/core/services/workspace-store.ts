import { HttpClient } from '@angular/common/http';
import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';
import { Subscription, exhaustMap, firstValueFrom, timer, timeout } from 'rxjs';
import { API_URL, apiMessage } from '../api';

export type ActionStatus = 'todo' | 'in progress' | 'done';
export interface ActionDraft {
  description: string;
  owner: string | null;
  dueDate: string | null;
  status: ActionStatus;
}
export interface WorkspaceAction extends ActionDraft {
  id: string;
  meetingId: string;
  completed: boolean;
  meetingTitle: string;
  /** AI left owner or date blank: the user should look at it. */
  needsReview?: boolean;
  /** Transcript line the AI took this from. */
  sourceQuote?: string | null;
}
export interface MeetingNotes {
  summary: string;
  decisions: string[];
  actions: WorkspaceAction[];
}
export interface WorkspaceMeeting {
  id: string;
  title: string;
  transcript: string;
  meetingDate: string;
  sample: boolean; // kept for the templates; real data is never a sample
}
export type AnalysisState = { status: 'idle' | 'loading' | 'error' | 'no-result'; message: string };

interface ActionDto {
  id: number;
  meetingId: number;
  description: string;
  owner: string | null;
  dueDate: string | null;
  status: ActionStatus;
  needsReview: boolean;
  sourceQuote: string | null;
}
interface MeetingDto {
  id: number;
  title: string;
  meetingDate: string;
  transcript: string;
  summary: string;
  decisions: string[];
  analysisStatus: 'pending' | 'processing' | 'done' | 'failed';
  analysisError: string | null;
  actions: ActionDto[];
}

const emptyNotes = (): MeetingNotes => ({ summary: '', decisions: [], actions: [] });
const API = `${API_URL}/meetings`;

/**
 * Client-side copy of the user's data, backed by the API.
 * Edits are applied immediately (optimistic) and rolled back by reloading the meeting if the server refuses.
 */
@Injectable({ providedIn: 'root' })
export class WorkspaceStore {
  private readonly http = inject(HttpClient);
  private readonly watches = new Map<string, Subscription>();
  private generation = 0;

  constructor() {
    inject(DestroyRef).onDestroy(() => this.stopWatches());
  }

  private stopWatches() {
    this.watches.forEach((watch) => watch.unsubscribe());
    this.watches.clear();
  }

  private watchAnalysis(id: string) {
    if (this.watches.has(id)) return;
    const generation = this.generation;
    const watch = timer(1000, 1500)
      .pipe(exhaustMap(() => this.http.get<MeetingDto>(`${API}/${id}`).pipe(timeout(15000))))
      .subscribe({
        next: (dto) => {
          if (generation !== this.generation) return;
          this.upsert(dto);
        },
        error: (error) => {
          if (generation !== this.generation) return;
          this.watches.delete(id);
          this.setAnalysis(
            id,
            'error',
            apiMessage(
              error,
              'Could not check analysis progress. Your meeting is saved. Retry to check again.',
            ),
          );
        },
      });
    this.watches.set(id, watch);
  }
  readonly storageError = signal('');
  readonly loadError = signal('');
  readonly loaded = signal(false);
  readonly meetings = signal<WorkspaceMeeting[]>([]);
  readonly analysis = signal<Record<string, AnalysisState>>({});
  private readonly notesById = signal<Record<string, MeetingNotes>>({});
  /** Actions created optimistically get a temporary id until the server answers. */
  private readonly pendingCreates = new Map<string, Promise<string>>();

  readonly actions = computed(() =>
    this.meetings().flatMap((m) =>
      this.notes(m.id).actions.map((a) => ({ ...a, meetingId: m.id, meetingTitle: m.title })),
    ),
  );

  meeting(id: string) {
    return this.meetings().find((m) => m.id === id);
  }
  notes(id: string): MeetingNotes {
    return Object.hasOwn(this.notesById(), id) ? this.notesById()[id] : emptyNotes();
  }

  reset() {
    this.generation++;
    this.stopWatches();
    this.pendingCreates.clear();
    this.meetings.set([]);
    this.notesById.set({});
    this.analysis.set({});
    this.loaded.set(false);
    this.storageError.set('');
    this.loadError.set('');
  }

  /** Loads every meeting with its notes. Fine for a small personal workspace. */
  async refresh(): Promise<void> {
    const generation = this.generation;
    try {
      const list = await firstValueFrom(this.http.get<{ id: number }[]>(API));
      if (generation !== this.generation) return;
      const details = await Promise.all(
        list.map((m) => firstValueFrom(this.http.get<MeetingDto>(`${API}/${m.id}`))),
      );
      if (generation !== this.generation) return;
      this.meetings.set([]);
      this.notesById.set({});
      details.forEach((d) => this.upsert(d));
      this.loadError.set('');
    } catch (e) {
      if (generation === this.generation)
        this.loadError.set(apiMessage(e, 'Could not load your meetings.'));
    } finally {
      if (generation === this.generation) this.loaded.set(true);
    }
  }

  private async reload(id: string, generation: number) {
    // A rollback belongs to the session that dispatched the edit, not whoever is signed in now.
    if (generation !== this.generation) return;
    try {
      const dto = await firstValueFrom(this.http.get<MeetingDto>(`${API}/${id}`));
      if (generation !== this.generation) return;
      this.upsert(dto);
    } catch {
      /* the error message is already shown */
    }
  }

  private upsert(d: MeetingDto) {
    const id = String(d.id);
    const meeting: WorkspaceMeeting = {
      id,
      title: d.title,
      transcript: d.transcript,
      meetingDate: d.meetingDate,
      sample: false,
    };
    this.meetings.update((list) =>
      list.some((m) => m.id === id)
        ? list.map((m) => (m.id === id ? meeting : m))
        : [meeting, ...list],
    );
    this.notesById.update((n) => ({
      ...n,
      [id]: {
        summary: d.summary,
        decisions: d.decisions ?? [],
        actions: d.actions.map((a) => this.toAction(a, d.title)),
      },
    }));
    if (d.analysisStatus === 'pending' || d.analysisStatus === 'processing') {
      this.setAnalysis(
        id,
        'loading',
        d.analysisStatus === 'pending'
          ? 'Meeting saved. Waiting for AI analysis. You can leave this page.'
          : 'Analysing transcript… Your meeting is saved. You can leave this page.',
      );
      this.watchAnalysis(id);
    } else {
      this.watches.get(id)?.unsubscribe();
      this.watches.delete(id);
      if (d.analysisStatus === 'failed')
        this.setAnalysis(
          id,
          'error',
          d.analysisError || 'The AI analysis failed. Your transcript is saved. Please retry.',
        );
      else this.setAnalysis(id, 'idle', this.doneMessage(d));
    }
  }

  private toAction(a: ActionDto, meetingTitle: string): WorkspaceAction {
    return {
      id: String(a.id),
      meetingId: String(a.meetingId),
      meetingTitle,
      description: a.description,
      owner: a.owner,
      dueDate: a.dueDate,
      status: a.status,
      completed: a.status === 'done',
      needsReview: a.needsReview,
      sourceQuote: a.sourceQuote,
    };
  }

  /** Return as soon as saved. The server worker runs AI; polling updates the UI. */
  async createMeeting(
    title: string,
    date: string,
    input: { text: string } | { file: File },
  ): Promise<string> {
    const generation = this.generation;
    const day = date || new Date().toLocaleDateString('en-CA'); // local YYYY-MM-DD
    const request =
      'file' in input
        ? this.http.post<MeetingDto>(`${API}/upload`, this.form(title, day, input.file))
        : this.http.post<MeetingDto>(API, { title, date: day, transcript: input.text });
    const dto = await firstValueFrom(request);
    if (generation !== this.generation)
      throw new Error('Your session changed. Please sign in again.');
    this.upsert(dto);
    const id = String(dto.id);
    return id;
  }
  private form(title: string, date: string, file: File) {
    const f = new FormData();
    f.append('file', file);
    f.append('title', title);
    f.append('date', date);
    return f;
  }

  saveNotes(id: string, summary: string, decisions: string[]): boolean {
    const clean = decisions.map((d) => d.trim()).filter(Boolean);
    if (summary.trim().length > 5000) {
      this.storageError.set('The summary must be 5,000 characters or fewer.');
      return false;
    }
    this.notesById.update((n) => ({
      ...n,
      [id]: { ...this.notes(id), summary: summary.trim(), decisions: clean },
    }));
    this.send(id, this.http.put(`${API}/${id}`, { summary: summary.trim(), decisions: clean }));
    return true;
  }

  addAction(meetingId: string, draft: ActionDraft): boolean {
    if (!draft.description.trim()) return false;
    const generation = this.generation;
    const tmp = `tmp-${crypto.randomUUID()}`;
    const title = this.meeting(meetingId)?.title ?? '';
    const local: WorkspaceAction = {
      ...draft,
      description: draft.description.trim(),
      owner: draft.owner?.trim() || null,
      id: tmp,
      meetingId,
      meetingTitle: title,
      completed: draft.status === 'done',
    };
    this.setActions(meetingId, (a) => [...a, local]);
    const created = firstValueFrom(
      this.http.post<ActionDto>(`${API}/${meetingId}/actions`, {
        description: local.description,
        owner: local.owner ?? '',
        dueDate: local.dueDate ?? '',
        status: local.status,
      }),
    ).then((dto) => {
      if (generation !== this.generation) return String(dto.id);
      this.setActions(meetingId, (a) =>
        a.map((x) => (x.id === tmp ? this.toAction(dto, title) : x)),
      );
      return String(dto.id);
    });
    this.pendingCreates.set(tmp, created);
    created.catch((e) => {
      if (generation !== this.generation) return;
      this.storageError.set(apiMessage(e, 'The task could not be saved.'));
      this.setActions(meetingId, (a) => a.filter((x) => x.id !== tmp));
    });
    return true;
  }

  updateAction(meetingId: string, id: string, draft: ActionDraft): boolean {
    if (!draft.description.trim() || !this.notes(meetingId).actions.some((a) => a.id === id))
      return false;
    const generation = this.generation;
    const next = {
      ...draft,
      description: draft.description.trim(),
      owner: draft.owner?.trim() || null,
    };
    this.setActions(meetingId, (list) =>
      list.map((a) =>
        a.id === id ? { ...a, ...next, completed: next.status === 'done', needsReview: false } : a,
      ),
    );
    this.send(
      meetingId,
      this.realId(id).then((rid) => {
        if (generation !== this.generation) return;
        return firstValueFrom(
          this.http.put(`${API_URL}/actions/${rid}`, {
            description: next.description,
            owner: next.owner ?? '',
            dueDate: next.dueDate ?? '',
            status: next.status,
          }),
        );
      }),
      generation,
    );
    return true;
  }

  completeAction(meetingId: string, id: string, completed: boolean) {
    const action = this.notes(meetingId).actions.find((a) => a.id === id);
    return action
      ? this.updateAction(meetingId, id, { ...action, status: completed ? 'done' : 'todo' })
      : false;
  }

  deleteAction(meetingId: string, id: string): boolean {
    const generation = this.generation;
    this.setActions(meetingId, (list) => list.filter((a) => a.id !== id));
    this.send(
      meetingId,
      this.realId(id).then((rid) => {
        if (generation !== this.generation) return;
        return firstValueFrom(this.http.delete(`${API_URL}/actions/${rid}`));
      }),
      generation,
    );
    return true;
  }

  isOverdue(action: ActionDraft, today = new Date()) {
    const local = today.toLocaleDateString('en-CA');
    return action.status !== 'done' && !!action.dueDate && action.dueDate < local;
  }

  /** (Re)runs the AI. The server keeps the user's own and edited items. */
  async analyze(id: string): Promise<void> {
    if (!this.meeting(id) || this.analysis()[id]?.status === 'loading') return;
    const generation = this.generation;
    this.setAnalysis(id, 'loading', 'Requesting analysis…');
    try {
      const dto = await firstValueFrom(this.http.post<MeetingDto>(`${API}/${id}/analyze`, {}));
      if (generation !== this.generation) return;
      this.upsert(dto);
    } catch (e) {
      if (generation === this.generation)
        this.setAnalysis(
          id,
          'error',
          apiMessage(e, 'Analysis failed. Your transcript is safe. Please retry.'),
        );
    }
  }

  private doneMessage(d: MeetingDto) {
    return d.decisions.length || d.actions.length
      ? 'Analysis complete. Please check items marked for review.'
      : 'Analysis complete. No decisions or action items were found.';
  }

  private realId(id: string): Promise<string> {
    return this.pendingCreates.get(id) ?? Promise.resolve(id);
  }
  private setActions(meetingId: string, fn: (a: WorkspaceAction[]) => WorkspaceAction[]) {
    const notes = this.notes(meetingId);
    this.notesById.update((n) => ({ ...n, [meetingId]: { ...notes, actions: fn(notes.actions) } }));
  }
  /** Runs a save in the background; on failure show why and restore the server's version. */
  private send(meetingId: string, request: unknown, generation = this.generation) {
    const p = request instanceof Promise ? request : firstValueFrom(request as never);
    p.then(() => {
      if (generation === this.generation) this.storageError.set('');
    }).catch((e) => {
      if (generation !== this.generation) return;
      this.storageError.set(apiMessage(e, 'Your change could not be saved.'));
      void this.reload(meetingId, generation);
    });
  }
  private setAnalysis(id: string, status: AnalysisState['status'], message: string) {
    this.analysis.update((s) => ({ ...s, [id]: { status, message } }));
  }
}
