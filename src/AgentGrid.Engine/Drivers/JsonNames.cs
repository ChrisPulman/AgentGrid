// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Drivers;

/// <summary>Names the JSON properties and values that the drivers use most.</summary>
internal static class JsonNames
{
    /// <summary>Gets the text <c>content</c>.</summary>
    public static ReadOnlySpan<byte> Content => "content"u8;

    /// <summary>Gets the text <c>control_response</c>.</summary>
    public static ReadOnlySpan<byte> ControlResponse => "control_response"u8;

    /// <summary>Gets the text <c>error</c>.</summary>
    public static ReadOnlySpan<byte> Error => "error"u8;

    /// <summary>Gets the text <c>id</c>.</summary>
    public static ReadOnlySpan<byte> Id => "id"u8;

    /// <summary>Gets the text <c>input</c>.</summary>
    public static ReadOnlySpan<byte> Input => "input"u8;

    /// <summary>Gets the text <c>message</c>.</summary>
    public static ReadOnlySpan<byte> Message => "message"u8;

    /// <summary>Gets the text <c>method</c>.</summary>
    public static ReadOnlySpan<byte> Method => "method"u8;

    /// <summary>Gets the text <c>params</c>.</summary>
    public static ReadOnlySpan<byte> Params => "params"u8;

    /// <summary>Gets the text <c>request</c>.</summary>
    public static ReadOnlySpan<byte> Request => "request"u8;

    /// <summary>Gets the text <c>request_id</c>.</summary>
    public static ReadOnlySpan<byte> RequestId => "request_id"u8;

    /// <summary>Gets the text <c>response</c>.</summary>
    public static ReadOnlySpan<byte> Response => "response"u8;

    /// <summary>Gets the text <c>result</c>.</summary>
    public static ReadOnlySpan<byte> Result => "result"u8;

    /// <summary>Gets the text <c>sessionId</c>.</summary>
    public static ReadOnlySpan<byte> SessionId => "sessionId"u8;

    /// <summary>Gets the text <c>status</c>.</summary>
    public static ReadOnlySpan<byte> Status => "status"u8;

    /// <summary>Gets the text <c>subtype</c>.</summary>
    public static ReadOnlySpan<byte> Subtype => "subtype"u8;

    /// <summary>Gets the text <c>type</c>.</summary>
    public static ReadOnlySpan<byte> Type => "type"u8;
}
