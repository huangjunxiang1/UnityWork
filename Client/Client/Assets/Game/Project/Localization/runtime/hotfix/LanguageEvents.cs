using System.Collections.Generic;

namespace Event
{
    sealed class EC_LanguageChanged
    {
        public readonly IReadOnlyDictionary<string, string> InterfaceTexts;

        public EC_LanguageChanged(IReadOnlyDictionary<string, string> interfaceTexts)
            => InterfaceTexts = interfaceTexts;
    }
}
