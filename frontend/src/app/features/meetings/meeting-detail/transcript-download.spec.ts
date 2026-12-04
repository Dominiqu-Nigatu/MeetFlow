import { TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { vi } from 'vitest';
import { MeetingDetail } from './meeting-detail';
import { WorkspaceStore } from '../../../core/services/workspace-store';

const transcript = 'Sam: Café planning.\r\n\r\nሰላም — keep the original text.\n';

describe('Original transcript download', () => {
  const meeting = signal<
    | { id: string; title: string; transcript: string; meetingDate: string; sample: boolean }
    | undefined
  >(undefined);
  let createUrl: ReturnType<typeof vi.fn>;
  let revokeUrl: ReturnType<typeof vi.fn>;
  let clicked: { filename: string; href: string } | undefined;
  const createDescriptor = Object.getOwnPropertyDescriptor(URL, 'createObjectURL');
  const revokeDescriptor = Object.getOwnPropertyDescriptor(URL, 'revokeObjectURL');

  beforeEach(async () => {
    meeting.set({
      id: '1',
      title: 'Planning / review',
      transcript,
      meetingDate: '2026-12-03',
      sample: false,
    });
    createUrl = vi.fn(() => 'blob:transcript-test');
    revokeUrl = vi.fn();
    clicked = undefined;
    Object.defineProperty(URL, 'createObjectURL', { configurable: true, value: createUrl });
    Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, value: revokeUrl });
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (
      this: HTMLAnchorElement,
    ) {
      clicked = { filename: this.download, href: this.href };
    });
    await TestBed.configureTestingModule({
      imports: [MeetingDetail],
      providers: [
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { paramMap: of(convertToParamMap({ id: '1' })) } },
        {
          provide: WorkspaceStore,
          useValue: {
            meeting: () => meeting(),
            notes: () => ({ summary: '', decisions: [], actions: [] }),
            analysis: signal({}),
            storageError: signal(''),
            loaded: signal(true),
            loadError: signal(''),
          },
        },
      ],
    }).compileComponents();
  });

  afterEach(() => {
    vi.restoreAllMocks();
    vi.useRealTimers();
    if (createDescriptor) Object.defineProperty(URL, 'createObjectURL', createDescriptor);
    else Reflect.deleteProperty(URL, 'createObjectURL');
    if (revokeDescriptor) Object.defineProperty(URL, 'revokeObjectURL', revokeDescriptor);
    else Reflect.deleteProperty(URL, 'revokeObjectURL');
  });

  it('downloads the exact UTF-8 original as a safely named txt file and releases the URL', async () => {
    const fixture = TestBed.createComponent(MeetingDetail);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('pre')).toBeNull();
    const button = [...fixture.nativeElement.querySelectorAll('button')].find((b: any) =>
      b.textContent.includes('Download transcript'),
    ) as HTMLButtonElement;
    expect(button).toBeTruthy();
    vi.useFakeTimers();
    button.click();
    expect(clicked).toEqual({
      filename: 'Planning - review-transcript.txt',
      href: 'blob:transcript-test',
    });
    const blob = createUrl.mock.calls[0][0] as unknown as Blob;
    expect(blob.type).toBe('text/plain;charset=utf-8');
    vi.advanceTimersByTime(1000);
    expect(revokeUrl).toHaveBeenCalledWith('blob:transcript-test');
    vi.useRealTimers();
    const text = await new Promise<string>((resolve, reject) => {
      const reader = new FileReader();
      reader.onload = () => resolve(reader.result as string);
      reader.onerror = reject;
      reader.readAsText(blob);
    });
    expect(text).toBe(transcript);
    expect(document.body.querySelector('a[download]')).toBeNull();
  });

  it('does not download when the meeting is unavailable', () => {
    meeting.set(undefined);
    const fixture = TestBed.createComponent(MeetingDetail);
    fixture.componentInstance.downloadTranscript();
    expect(createUrl).not.toHaveBeenCalled();
  });

  it('shows a useful error if the browser cannot create a download', () => {
    createUrl.mockImplementation(() => {
      throw new Error('Unavailable');
    });
    const fixture = TestBed.createComponent(MeetingDetail);
    fixture.componentInstance.downloadTranscript();
    fixture.detectChanges();
    expect(fixture.componentInstance.downloadError()).toContain('Please try again');
    expect(document.body.querySelector('a[download]')).toBeNull();
  });
});
