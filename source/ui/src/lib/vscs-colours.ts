// The VSCS's colours, as vatSys's own VSCS has them (the Australia profile's Colours.xml). Hard-coded here for now: they
// will be made configurable.

export const VSCS_COLOURS = {
    /** A selected button or tab (VSCSButtonSelected). */
    selected: "#F1B2E1",
    /** A frequency that can be transmitted on (VSCSActiveFrequency). */
    activeFrequency: "#00EB00",
    /** A frequency receiving a transmission (VSCSReceivingFrequency). */
    receivingFrequency: "#FFFFFF",
    /** A frequency that is receive only (VSCSFrequencyWarning). */
    frequencyWarning: "#EBEB00",
} as const;
