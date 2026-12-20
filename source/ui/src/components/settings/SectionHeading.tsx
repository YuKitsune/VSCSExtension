import type {ReactNode} from "react";

// A section's heading in the settings, as the vacs client's: uppercase, over a line
function SectionHeading({children}: {children: ReactNode}) {
    return <p className="w-full text-center border-b-2 border-zinc-200 uppercase font-semibold">{children}</p>;
}

export default SectionHeading;
