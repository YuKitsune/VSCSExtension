import {clsx} from "clsx";
import {type ReactNode, useState} from "react";
import CloseButton from "../components/CloseButton.tsx";
import CallList from "../components/telephone/CallList.tsx";
import TelephoneDirectory from "../components/telephone/TelephoneDirectory.tsx";

type Section = "dir" | "call-list";

const TITLES: Record<Section, string> = {
    dir: "Telephone Directory",
    "call-list": "Call List",
};

/**
 * The vacs client's telephone page (pages/TelephonePage.tsx), over the panels: the directory of everyone who can be
 * called, and the call list. Its sections are chosen down its right; it has no dial pad or ignore list, as vatSys
 * calls go over its lines.
 */
function TelephonePage() {
    const [section, setSection] = useState<Section>("call-list");

    return (
        <div className="h-full w-full bg-blue-700 px-2 pb-2 flex flex-col rounded-md">
            <p className="w-full text-white bg-blue-700 font-semibold text-center">{TITLES[section]}</p>
            <div className="w-full grow min-h-0 rounded-b-sm bg-gray-500 flex flex-row">
                <div className="grow min-w-0 h-full bg-[#B5BBC6] rounded-lg border-[3px] border-gray-600">
                    {section === "dir" ? <TelephoneDirectory /> : <CallList />}
                </div>
                <div className="w-[4.75rem] h-full shrink-0 pt-12 pb-1 flex flex-col justify-between items-center">
                    <div className="w-full flex flex-col gap-[2px]">
                        <SectionButton section="dir" active={section} onChoose={setSection}>
                            <p>Dir.</p>
                        </SectionButton>
                        <SectionButton section="call-list" active={section} onChoose={setSection}>
                            <p>
                                Call
                                <br />
                                List
                            </p>
                        </SectionButton>
                    </div>
                    <CloseButton className="h-16" />
                </div>
            </div>
        </div>
    );
}

// A section's key, as the vacs client's: it reaches left into the section it shows, which it joins while chosen
function SectionButton(props: {
    section: Section;
    active: Section;
    onChoose: (section: Section) => void;
    children: ReactNode;
}) {
    const chosen = props.section === props.active;

    return (
        <button
            className={clsx(
                "relative w-full h-16 rounded-r-lg border-2 border-l-0 font-semibold text-lg leading-5",
                "border-t-gray-100 border-r-gray-700 border-b-gray-700",
                "shadow-[0_-1px_0_0_#364153,1px_0_0_0_#364153,0_1px_0_0_#364153]",
                chosen
                    ? "bg-[#B5BBC6] border-gray-600 pointer-events-none"
                    : "bg-[#959CA8] active:border-r-gray-100 active:border-b-gray-100 active:border-t-gray-700",
            )}
            disabled={chosen}
            onClick={() => props.onChoose(props.section)}
        >
            {/* Covers the section's border where the key joins it */}
            {chosen && <span className="absolute top-0 -left-[3px] w-[3px] h-full bg-[#B5BBC6]" />}
            {props.children}
        </button>
    );
}

export default TelephonePage;
