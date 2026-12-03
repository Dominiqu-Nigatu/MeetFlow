import { Component, inject, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Button } from '../../atoms/button/button';
import { Input } from '../../atoms/input/input';
import { FileUpload } from '../../atoms/file-upload/file-upload';

import { WorkspaceStore } from '../../../../core/services/workspace-store';
import { apiMessage } from '../../../../core/api';

export interface MeetingUploadData {
  title: string;
  file: File;
  meetingDate?: string;
}

@Component({
  selector: 'app-meeting-upload-panel',
  standalone: true,
  imports: [Button, Input, FileUpload, RouterLink],
  templateUrl: './meeting-upload-panel.html',
  styleUrl: './meeting-upload-panel.scss',
})
export class MeetingUploadPanel {
  private readonly store = inject(WorkspaceStore);
  readonly saving = signal(false);
  readonly successMessage = signal('');
  readonly savedMeetingId = signal('');
  readonly errorMessage = signal('');
  title = signal('');
  readonly meetingDate = signal('');
  readonly transcriptText = signal('');
  readonly mode = signal<'file' | 'text'>('file');
  private static nextId = 0;
  readonly formId = `transcript-intake-${MeetingUploadPanel.nextId++}`;
  selectedFile = signal<File | null>(null);

  uploadSubmitted = output<MeetingUploadData>();

  setMode(mode: 'file' | 'text'): void {
    if (this.saving()) return;
    this.mode.set(mode);
    this.errorMessage.set('');
    this.successMessage.set('');
  }

  canSubmit(): boolean {
    return (
      !!this.title().trim() &&
      (this.mode() === 'file' ? !!this.selectedFile() : !!this.transcriptText().trim())
    );
  }

  onValidationError(message: string): void {
    this.selectedFile.set(null);
    this.errorMessage.set(message);
    this.successMessage.set('');
  }

  onTitleChange(value: string): void {
    this.title.set(value);
    this.successMessage.set('');
  }

  onFileSelected(file: File): void {
    this.selectedFile.set(file);
    this.successMessage.set('');
    this.errorMessage.set('');
  }

  onFileRemoved(): void {
    this.selectedFile.set(null);
  }

  async onSubmit(event: Event): Promise<void> {
    event.preventDefault();

    const title = this.title().trim();
    const file = this.selectedFile();

    if (this.saving()) return;
    if (!this.canSubmit()) {
      this.errorMessage.set('Please provide a meeting title and transcript.');
      return;
    }

    this.saving.set(true);
    this.successMessage.set('');
    this.errorMessage.set('');
    try {
      const date = this.meetingDate() || undefined;
      const text = this.transcriptText();
      if (this.mode() === 'file' && !/\.(txt|vtt|md)$/i.test(file!.name))
        throw new Error('Please choose a TXT, VTT or MD transcript.');
      // Saving returns immediately; the store watches the background AI job.
      const id = await this.store.createMeeting(
        title,
        date ?? '',
        this.mode() === 'file' ? { file: file! } : { text },
      );
      this.savedMeetingId.set(id);
      const state = this.store.analysis()[id];
      this.successMessage.set(
        state?.status === 'error'
          ? `Saved, but the AI analysis failed: ${state.message} Open the meeting to retry.`
          : state?.status === 'loading'
            ? 'Meeting added. AI analysis will continue in the background.'
            : 'Meeting added. Analysis complete.',
      );
      this.uploadSubmitted.emit({
        title,
        file:
          this.mode() === 'file'
            ? file!
            : new File([text], 'Pasted transcript.txt', { type: 'text/plain' }),
        ...(date ? { meetingDate: date } : {}),
      });
    } catch (error) {
      this.errorMessage.set(
        error instanceof Error && !('status' in error)
          ? error.message
          : apiMessage(error, 'Could not save your transcript. Please try again.'),
      );
    } finally {
      this.saving.set(false);
    }
  }
}
