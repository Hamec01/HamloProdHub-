# Regenerates hub.json (the list of repositories and plug-ins the hub knows).
import json, os

HERE = os.path.dirname(os.path.abspath(__file__))


def product(**k):
    return k


P = [
    product(id="rack", name="HamloRack", about="Рэк: эквалайзер и все эффекты", repo="HPEQ", source="", build="rack",
            target="HPEQ_VST3", artefact="HPEQ_artefacts/Release/VST3/HamloRack.vst3",
            paths=["CMakeLists.txt", "Source", "Assets", "cmake", "Plugins", "scripts/hamlorack"],
            versionFile="CMakeLists.txt", versionRegex=r"juce_add_plugin\(HPEQ\s+VERSION\s+([\d.]+)",
            replaces=["HPEQ.vst3"]),
    product(id="tochka", name="HamloTochka", about="Динамический эквалайзер", repo="HPEQ", source="", build="rack",
            target="HamloTochka_VST3",
            artefact="Plugins/HamloTochka/HamloTochka_artefacts/Release/VST3/HamloTochka.vst3",
            paths=["CMakeLists.txt", "Source", "Assets", "cmake", "Plugins/HamloTochka"],
            versionFile="Plugins/HamloTochka/CMakeLists.txt", versionRegex=r"\bVERSION\s+([\d.]+)"),
]
for n, j, a in [("Comp", "HAMLOCOMP", "Компрессор"), ("Udarnik", "HAMLOUDARNIK", "Транзиент-шейпер"),
                ("RedWall", "HAMLOREDWALL", "Лимитер"), ("Mag", "HAMLOMAG", "Сатуратор"),
                ("Verb", "HAMLO_VERB", "Ревербератор"), ("Echo", "HAMLO_ECHO", "Дилэй"),
                ("Zastava", "HAMLO_ZASTAVA", "Гейт и экспандер"), ("Shirota", "HAMLO_SHIROTA", "Стерео и пространство"),
                ("Fader", "HAMLO_FADER", "Уровень: Trim, Match, Ride"),
                ("Revolution", "HAMLO_REVOLUTION", "Ритмический мультиэффект")]:
    N = "Hamlo" + n
    s = "Plugins/" + N
    P.append(product(id=n.lower(), name=N, about=a, repo="HPEQ", source=s, build=n.lower(), preTarget=N + "_Assets",
                     target=N + "_VST3", artefact=f"{N}_artefacts/Release/VST3/{N}.vst3", paths=[s],
                     defines=[f"{j}_JUCE_DIR={{build}}/rack/_deps/juce-src"], needsConfigured="rack",
                     versionFile=s + "/CMakeLists.txt", versionRegex=r"project\(\w+\s+VERSION\s+([\d.]+)"))
P += [
    product(id="hpdg", name="HPDG", about="Генератор драмов", repo="HPDG", source="", build="hpdg", target="HPDG_VST3",
            artefact="HPDG_artefacts/Release/VST3/HPDG.vst3",
            paths=["CMakeLists.txt", "Source", "Assets", "Samples", "JUCE"], defines=["HPDG_TESTBETA8=OFF"],
            versionFile="CMakeLists.txt", versionRegex=r"project\(HPDG\s+VERSION\s+([\d.]+)",
            versionLabelRegex=r'HPDG_VERSION_LABEL\s+"([^"]+)"', replaces=["HPDG TESTBETA8.vst3"]),
    product(id="808", name="HPDG 808", about="Бас-синтезатор 808", repo="HPDG808", source="", build="808",
            target="HPDG808_VST3", artefact="HPDG808_artefacts/Release/VST3/HPDG 808.vst3",
            paths=["CMakeLists.txt", "Source", "JUCE"], versionFile="CMakeLists.txt",
            versionRegex=r"HPDG808_VERSION\s+([\d.]+)"),
    product(id="sampler", name="HPSAMPLER", about="Семплер и чоппер, стемы", repo="HPSAMPLER", source="", build="sampler",
            target="HPSAMPLER_VST3", artefact="HPSAMPLER_artefacts/Release/VST3/HPSAMPLER.vst3",
            paths=["CMakeLists.txt", "src", "HPBridgeCore", "third_party", "assets", "stems_helper"],
            defines=["HPSAMPLER_JUCE_DIR={root}/HPDG808/JUCE"], needsRepo="HPDG808", versionFile="CMakeLists.txt",
            versionRegex=r"project\(HPSAMPLER\s+VERSION\s+([\d.]+)"),
]
R = [dict(id="HPEQ", name="HamloRack и эффекты", url="https://github.com/Hamec01/HPEQ.git", branch="main"),
     dict(id="HPDG", name="HPDG", url="https://github.com/Hamec01/HPDG.git", branch="main"),
     dict(id="HPDG808", name="HPDG 808", url="https://github.com/Hamec01/HPDG808.git", branch="main"),
     dict(id="HPSAMPLER", name="HPSAMPLER", url="https://github.com/Hamec01/HamloProdSampler-.git", branch="main")]
with open(os.path.join(HERE, "hub.json"), "w", encoding="utf-8", newline="\n") as f:
    json.dump(dict(repos=R, products=P), f, ensure_ascii=False, indent=2)
