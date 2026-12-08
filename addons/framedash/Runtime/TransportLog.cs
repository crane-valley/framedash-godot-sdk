namespace Framedash
{
	/// <summary>
	/// Pure formatting helpers for transport log lines, extracted so the message
	/// shape is unit-testable without the Godot engine.
	/// </summary>
	public static class TransportLog
	{
		public const int MaxLoggedBodyLength = 500;

		public static string FormatFlushSuccess(int eventCount, long statusCode)
			=> $"[Framedash] Flushed {eventCount} {Noun(eventCount)} (HTTP {statusCode}).";

		public static string FormatKeptForLaterFlush(string reason, int eventCount)
			=> $"[Framedash] {reason}; keeping {eventCount} {Noun(eventCount)} in memory for a later flush.";

		public static string FormatDropped(string reason, int eventCount)
			=> $"[Framedash] {reason}; dropping {eventCount} {Noun(eventCount)}.";

		private static string Noun(int eventCount) => eventCount == 1 ? "event" : "events";

		// The body is untrusted (a proxy or captive portal may have answered): a raw newline would forge log lines.
		public static string FormatResponseBody(string body)
		{
			if (string.IsNullOrEmpty(body)) return string.Empty;

			int length = body.Length < MaxLoggedBodyLength ? body.Length : MaxLoggedBodyLength;
			if (length < body.Length && char.IsHighSurrogate(body[length - 1])) length--;
			char[] characters = body.ToCharArray(0, length);
			for (int i = 0; i < characters.Length; i++)
			{
				if (char.IsControl(characters[i])) characters[i] = ' ';
			}
			return new string(characters);
		}
	}
}
