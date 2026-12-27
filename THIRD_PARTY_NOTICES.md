# Third-Party Notices

This project builds and redistributes the following open-source components:

| Component | Source | Revision | License |
| --- | --- | --- | --- |
| RDPWrap | https://github.com/stascorp/rdpwrap | `a5c64a43319e4e375b391ad42c41504bcb349b4a` | Apache-2.0 |
| RDPWrapOffsetFinder | https://github.com/llccd/RDPWrapOffsetFinder | `47b624bf0d2b6e13573e50152b0398eca9fac4ed` | MIT |
| Zydis | https://github.com/zyantific/zydis | `938b5158fd7db5043f88285b23470c8b3b02108a` | MIT |
| Zycore | https://github.com/zyantific/zycore-c | `75a36c45ae1ad382b0f4e0ede0af84c11ee69928` | MIT |

License texts are included in the repository and release packages under `licenses/`.

RDPWrap is built from its unmodified upstream source. RDPWrapOffsetFinder is built from upstream source with an output-flush change applied at build time so redirected CLI output is not lost.
