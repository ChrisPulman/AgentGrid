# Button icons

The Master uses reusable action templates in `Themes/ActionIcons.axaml`. A compact control uses a `Glyph-` template. A control where the wording distinguishes an important choice uses a `Caption-` template with a visible label. Buttons keep their original commands, keyboard behavior and text content. Hover for a description, or navigate by the accessible name with a screen reader.

The same operation uses the same symbol across screens. In the composer, the waveform opens audio attachments and the microphone starts dictation. Recording changes to a stop control while active. In the update center the circular arrow checks the selected channel, the download arrow retrieves the signed package, the box installs it and the power symbol restarts the client. The clock defers the offer.

Use a semantic template key independent of the translated button text. Assign a tooltip and accessible name describing the action. For code-created controls, use `ButtonPresentation` to update the template, hint and name together. Keep labels on permission choices, destructive confirmations and data-dependent actions. Phone controls pair a vector symbol with a touch-sized caption because hover may be unavailable.

## Distinguishing adjacent actions

In the Project sidebar, **Fetch** uses a cloud download, **Pull** uses an incoming arrow and **Push** uses a cloud upload. During a merge, the checked branch finishes the merge and the cancel symbol aborts it. Both actions keep their labels even when the sidebar is narrow.

In shared project tools, the package downloads a new tool and the circular update arrow changes the selected revision. In the voice editor, the audio file imports a recording and the paperclip attaches it to the prompt.

## Artwork

The Master embeds selected paths from [Material Design Icons 7.4.47](https://github.com/Templarian/MaterialDesign-SVG/tree/v7.4.47) by Pictogrammers. The paths were converted from SVG to Avalonia geometry and use the current theme foreground. See the [collection license](licenses/material-design-icons.md) and [Apache License 2.0](licenses/apache-2.0.txt). The application requires no icon font, external service or runtime download.
