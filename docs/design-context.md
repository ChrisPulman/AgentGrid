# Review design context

Start a trusted local development server. In the Master, open the project and choose **Preview local web page**. Enter the Chromium executable and a loopback URL, allow the connection and open the isolated preview. The preview uses a temporary profile independent of the workspace browser.

1. Choose **Select element** or **Select region**. Click or drag in the browser. Press Escape to cancel.
2. Describe the requested change and choose **Review selection**. The default annotation contains the origin, structural path or region, viewport bounds and your note. The full page URL stays local.
3. Expand **Optional design context** only if you need additional files. Each button captures one item for local review. Choose **Include** or **Exclude** in its review window. Excluding an item removes any previously approved copy of that kind. **Remove all** clears every optional file.
4. Confirm the annotation and included files, then add them to the draft. Check the attachments and destination in the composer before sending. No provider receives the capture during review.

| Optional item | What the file contains |
| --- | --- |
| Selector | A structural CSS path verified against one element. It omits IDs and classes. |
| Source location | An instrumented project-relative hint such as `data-source-location="src/Card.tsx:12:4"` or `data-source-file="src/Card.tsx" data-source-line="12"`. Check the hint against your checkout. |
| Sanitised HTML | Bounded tag structure with attributes, text and private subtrees removed. |
| Computed styles | Selected layout, type and colour properties, excluding URLs and custom properties. |
| Screenshot | A PNG of the visible selection. |
| Recording | Six numbered PNG frames sampled about 600 ms apart plus capture time. Review every frame. There is no audio. |

Regions support screenshots and recordings. Select an element for the four text options. Each image capture is limited to four million pixels and each screenshot or recording group to 4 MiB. Keep the target visible, stationary and at normal zoom. A changed page, unsupported pixel scale, detected shadow tree or ambiguous mask can prevent capture.

Form controls, editable fields, embedded documents and marked private content are masked. Mark sensitive containers with `data-private`. Other visible text, images and undiscoverable closed shadow content may still appear in screenshots. Only capture pages you control and inspect the exact images before sharing.

After applying a fix, choose **Reload and retest**. The preview reloads the same URL and looks for the structural target or viewport region again. Check that the target still represents the intended element. Missing, ambiguous or unsafe targets require a fresh selection. Old approvals cannot be reused after changing the note, selecting a new target, navigating or reloading.
