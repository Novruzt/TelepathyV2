using System;
using System.Xml;
using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.Prefabs2;

namespace TelepathyV2
{
    // Keep the control beside Skills. The widget includes extra room for the unmet-hero notice.
    [PrefabExtension("EncyclopediaHeroPage", "descendant::TextWidget[@Text='@SkillsText']")]
    public sealed class EncyclopediaHeroPagePrefabExtension : PrefabExtensionInsertPatch
    {
        public override InsertType Type => InsertType.Prepend;

        [PrefabExtensionXmlNode]
        public XmlNode GetPrefabExtension()
        {
            const string resource = "TelepathyV2.EncyclopediaHeroPageInject.xml";
            var document = new XmlDocument { XmlResolver = null };
            using (var stream = typeof(EncyclopediaHeroPagePrefabExtension).Assembly.GetManifestResourceStream(resource))
            {
                if (stream == null)
                    throw new InvalidOperationException($"Missing embedded prefab {resource}.");

                document.Load(stream);
            }

            return document.DocumentElement;
        }
    }
}
