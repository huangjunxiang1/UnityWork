using System.Collections.Generic;

namespace Event
{
    sealed class EC_LanguageChange
    {
        public readonly IReadOnlyDictionary<string, string> InterfaceTexts;

        public EC_LanguageChange(IReadOnlyDictionary<string, string> interfaceTexts)
            => InterfaceTexts = interfaceTexts;
    }
}
